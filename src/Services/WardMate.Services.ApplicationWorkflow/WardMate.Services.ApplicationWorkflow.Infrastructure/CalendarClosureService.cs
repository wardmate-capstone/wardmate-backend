using Microsoft.EntityFrameworkCore;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;
namespace WardMate.Services.ApplicationWorkflow.Infrastructure;

internal static class CalendarLocks
{
    // Always before application row locks. Shared submit/resubmit; exclusive calendar writes.
    public static Task Read(WorkflowDbContext db, CancellationToken ct) =>
        db.Database.IsRelational() ? db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock_shared(1464680778)", ct) : Task.CompletedTask;
    public static Task Write(WorkflowDbContext db, CancellationToken ct) =>
        db.Database.IsRelational() ? db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(1464680778)", ct) : Task.CompletedTask;
    public static async Task Load(WorkflowDbContext db, ApplicationRecord a, CancellationToken ct) =>
        a.CalendarClosures = (await db.CalendarClosures.AsNoTracking().Where(x => x.CancelledAtUtc == null && (x.WardCode == null || x.WardCode == a.WardCode)).ToArrayAsync(ct)).Select(x => x.Interval()).ToArray();
}
public sealed class CalendarClosureService(WorkflowDbContext db, IWorkflowDirectory directory, TimeProvider clock) : ICalendarClosureService
{
    private static WorkflowResult<T> Fail<T>(int status,string code,string text) => WorkflowResult<T>.Fail(status,"staffing."+code,text);
    private static bool Ward(CalendarActor a) => !string.IsNullOrWhiteSpace(a.WardCode);
    private static bool Reason(string? s) => !string.IsNullOrWhiteSpace(s) && s.Trim().Length <= 500;
    private static string? ActorName(CalendarActor a) => string.IsNullOrWhiteSpace(a.FullName) ? null : a.FullName.Trim();
    public async Task<WorkflowResult<ClosureDto[]>> List(CalendarActor a, DateOnly from, DateOnly to, CancellationToken ct)
    {
        if (!a.CanManageNational && !(a.CanReadWard && Ward(a))) return Fail<ClosureDto[]>(403,"forbidden","Không có quyền xem lịch.");
        if (from == default || to == default || to < from || to.DayNumber-from.DayNumber > 399) return Fail<ClosureDto[]>(400,"invalid_date","Khoảng ngày tối đa 400 ngày, gồm cả hai đầu.");
        var rows = await db.CalendarClosures.AsNoTracking().Where(x => x.ClosureDate >= from && x.ClosureDate <= to &&
            (x.WardCode == null || !a.CanManageNational && x.WardCode == a.WardCode)).OrderBy(x=>x.ClosureDate).ThenBy(x=>x.Id).ToArrayAsync(ct);
        return WorkflowResult<ClosureDto[]>.Ok(rows.Select(ClosureDto.From).ToArray());
    }
    public async Task<WorkflowResult<YearlyClosureView>> ListByYear(CalendarActor a, int year, string? wardCode, bool includeCancelled, CancellationToken ct)
    {
        if (!a.CanManageNational && !(a.CanReadWard && Ward(a)) && !a.CanReadPublicNational)
            return Fail<YearlyClosureView>(403, "forbidden", "Không có quyền xem lịch nghỉ năm.");
        if (year is < 2000 or > 2100)
            return Fail<YearlyClosureView>(400, "invalid_date", "Năm phải nằm trong khoảng 2000–2100.");

        var isStaffOrManager = a.CanReadWard && Ward(a);
        var effectiveWard = a.CanManageNational && !isStaffOrManager && !a.CanReadPublicNational
            ? null
            : isStaffOrManager
                ? a.WardCode!.Trim()
                : string.IsNullOrWhiteSpace(wardCode) ? null : wardCode.Trim();
        var activeOnly = !includeCancelled || (a.CanReadPublicNational && !a.CanManageNational && !isStaffOrManager);

        var from = new DateOnly(year, 1, 1);
        var to = new DateOnly(year, 12, 31);
        var rows = await db.CalendarClosures.AsNoTracking()
            .Where(x => x.ClosureDate >= from && x.ClosureDate <= to
                && (x.WardCode == null || (effectiveWard != null && x.WardCode == effectiveWard))
                && (!activeOnly || x.CancelledAtUtc == null))
            .OrderBy(x => x.ClosureDate)
            .ThenBy(x => x.WardCode == null ? 0 : 1)
            .ThenBy(x => x.Id)
            .ToArrayAsync(ct);

        var items = rows.Select(ClosureDto.From).ToArray();
        var active = items.Where(x => !x.Cancelled).ToArray();
        return WorkflowResult<YearlyClosureView>.Ok(new(
            year,
            effectiveWard,
            active.Length,
            active.Count(x => x.WardCode is null),
            active.Count(x => x.WardCode is not null),
            items));
    }
    public async Task<WorkflowResult<TodayHolidayNotice>> GetToday(CalendarActor a, bool notifyInApp, CancellationToken ct)
    {
        if (!a.CanReadWard || !Ward(a))
            return Fail<TodayHolidayNotice>(403, "forbidden", "Chỉ Manager và cán bộ một cửa thuộc phường được kiểm tra thông báo ngày nghỉ hôm nay.");

        var now = clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now.AddHours(7));
        var closures = await db.CalendarClosures.AsNoTracking()
            .Where(x => x.ClosureDate == today && x.CancelledAtUtc == null && (x.WardCode == null || x.WardCode == a.WardCode))
            .OrderBy(x => x.WardCode == null ? 0 : 1)
            .ThenBy(x => x.Id)
            .ToArrayAsync(ct);

        if (closures.Length == 0)
            return WorkflowResult<TodayHolidayNotice>.Ok(new(today, false, false, null, []));

        var message = $"Hôm nay ({today:dd/MM/yyyy}) là ngày nghỉ lễ: {string.Join("; ", closures.Select(x => x.Reason))}.";
        var queued = false;
        if (notifyInApp)
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await StaffingLocks.Ward(db, a.WardCode!, ct);
            var alreadyNotified = await db.HolidayLoginNotices.AnyAsync(x => x.UserId == a.Id && x.NoticeDate == today, ct);
            if (!alreadyNotified)
            {
                db.HolidayLoginNotices.Add(new HolidayLoginNotice
                {
                    UserId = a.Id,
                    NoticeDate = today,
                    NotifiedAtUtc = now
                });
                WorkflowOutboxCapture.Staffing(db, a.WardCode!, closures[0].Id, a.Id, "HOLIDAY_TODAY", a.CanManageWard, now);
                await db.SaveChangesAsync(ct);
                queued = true;
            }
            await tx.CommitAsync(ct);
        }

        return WorkflowResult<TodayHolidayNotice>.Ok(new(today, true, queued, message, closures.Select(ClosureDto.From).ToArray()));
    }
    public async Task<WorkflowResult<NationalYearPreview>> PreviewNationalYear(CalendarActor a, int year, bool includeSubstituteDays, bool nationalDayAdjacentBefore, CancellationToken ct)
    {
        if (!a.CanManageNational) return Fail<NationalYearPreview>(403, "forbidden", "Chỉ IT Admin được xem trước lịch nghỉ lễ cấp quốc gia.");
        if (year is < 2000 or > 2100) return Fail<NationalYearPreview>(400, "invalid_date", "Năm phải nằm trong khoảng 2000–2100.");

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime.AddHours(7));
        var from = new DateOnly(year, 1, 1);
        var to = new DateOnly(year, 12, 31);
        var existing = await db.CalendarClosures.AsNoTracking()
            .Where(x => x.WardCode == null && x.CancelledAtUtc == null && x.ClosureDate >= from && x.ClosureDate <= to)
            .ToDictionaryAsync(x => x.ClosureDate, x => x.Reason, ct);

        var preset = VietnamHolidayCalendar.Generate(year, includeSubstituteDays, nationalDayAdjacentBefore);
        var items = preset.Select(h =>
        {
            var exists = existing.TryGetValue(h.Date, out var existingReason);
            var isPast = h.Date < today;
            return new NationalYearPreviewItem(h.Date, h.Reason, h.IsSubstitute, exists, isPast, existingReason);
        }).ToArray();

        return WorkflowResult<NationalYearPreview>.Ok(new(
            year,
            items.Count(x => !x.AlreadyExists && !x.IsPast),
            items.Count(x => x.AlreadyExists),
            items.Count(x => !x.AlreadyExists && x.IsPast),
            items));
    }
    public async Task<WorkflowResult<NationalYearSyncResult>> SyncNationalYear(CalendarActor a, NationalYearSyncInput input, CancellationToken ct)
    {
        if (!a.CanManageNational) return Fail<NationalYearSyncResult>(403, "forbidden", "Chỉ IT Admin được cập nhật lịch nghỉ lễ cấp quốc gia cả năm.");
        var now = clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now.AddHours(7));
        if (input.Year is < 2000 or > 2100 || input.Year < today.Year || input.Year > today.Year + 1)
            return Fail<NationalYearSyncResult>(400, "invalid_date", $"Chỉ được đồng bộ lịch nghỉ cho năm {today.Year} hoặc {today.Year + 1}.");
        if (input.Overrides is { Length: > 100 })
            return Fail<NationalYearSyncResult>(400, "invalid_input", "Tối đa 100 ngày điều chỉnh trong một lần đồng bộ.");

        var desired = new Dictionary<DateOnly, string>();
        if (input.UseVietnamPreset)
        {
            foreach (var h in VietnamHolidayCalendar.Generate(input.Year, input.IncludeSubstituteDays, input.NationalDayAdjacentBefore))
                desired[h.Date] = h.Reason;
        }
        if (input.Overrides is not null)
        {
            foreach (var entry in input.Overrides)
            {
                if (entry.Date.Year != input.Year)
                    return Fail<NationalYearSyncResult>(400, "invalid_date", $"Ngày {entry.Date:dd/MM/yyyy} không thuộc năm {input.Year}.");
                if (!Reason(entry.Reason))
                    return Fail<NationalYearSyncResult>(400, "reason_required", "Cần lý do từ 1 đến 500 ký tự cho mỗi ngày nghỉ.");
                desired[entry.Date] = entry.Reason.Trim();
            }
        }
        if (desired.Count == 0)
            return Fail<NationalYearSyncResult>(400, "invalid_input", "Cần chọn mẫu lịch Việt Nam hoặc cung cấp ít nhất một ngày nghỉ để đồng bộ.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CalendarLocks.Write(db, ct);
        now = clock.GetUtcNow().UtcDateTime;
        today = DateOnly.FromDateTime(now.AddHours(7));
        var old = await db.CalendarClosures.AsNoTracking().Where(x => x.CancelledAtUtc == null).ToArrayAsync(ct);
        var existingDates = old.Where(x => x.WardCode == null && x.ClosureDate.Year == input.Year).Select(x => x.ClosureDate).ToHashSet();

        var added = new List<CalendarClosure>();
        var skippedExisting = 0;
        var skippedPast = 0;
        foreach (var (date, reason) in desired.OrderBy(x => x.Key))
        {
            if (date < today)
            {
                skippedPast++;
                continue;
            }
            if (existingDates.Contains(date))
            {
                skippedExisting++;
                continue;
            }
            var row = new CalendarClosure
            {
                WardCode = null,
                ClosureDate = date,
                Reason = reason,
                CreatedBy = a.Id,
                CreatedByName = ActorName(a),
                WardName = null,
                CreatedAtUtc = now,
                EffectiveFromUtc = date == today ? now : DateTime.SpecifyKind(date.ToDateTime(TimeOnly.MinValue).AddHours(-7), DateTimeKind.Utc)
            };
            db.CalendarClosures.Add(row);
            added.Add(row);
        }

        var rescheduled = added.Count > 0
            ? await Reschedule(a, added[0], old, [.. old, .. added], now, false, ct)
            : 0;
        var cancelledShifts = 0;
        foreach (var row in added) cancelledShifts += await ShiftAutoCancel.ForClosureAsync(db, row, a.Id, now, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);

        return WorkflowResult<NationalYearSyncResult>.Ok(new(
            input.Year,
            added.Count,
            skippedExisting,
            skippedPast,
            rescheduled,
            added.Select(ClosureDto.From).ToArray(),
            cancelledShifts));
    }
    public async Task<WorkflowResult<ClosureChange>> Create(CalendarActor a, ClosureInput input, bool national, CancellationToken ct)
    {
        if (national ? !a.CanManageNational : !a.CanManageWard || !Ward(a)) return Fail<ClosureChange>(403,"forbidden","Không có quyền khai báo lịch trong phạm vi này.");
        if (!Reason(input.Reason)) return Fail<ClosureChange>(400,"reason_required","Cần lý do từ 1 đến 500 ký tự sau khi bỏ khoảng trắng.");
        // Ward name is a display snapshot only: an IAM hiccup must not block declaring a closure. HTTP stays outside the transaction.
        string? wardName = null;
        if (!national)
            try { wardName = await directory.WardName(a.WardCode!, ct); }
            catch (Exception e) when (e is HttpRequestException or System.Text.Json.JsonException) { wardName = null; }
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CalendarLocks.Write(db,ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var today = DateOnly.FromDateTime(now.AddHours(7));
        if (input.Date < today || input.Date > today.AddDays(366)) return Fail<ClosureChange>(400,"invalid_date","Ngày phải từ hôm nay đến 366 ngày tiếp theo.");
        var ward = national ? null : a.WardCode;
        if (await db.CalendarClosures.AnyAsync(x=>x.WardCode==ward && x.ClosureDate==input.Date && x.CancelledAtUtc==null,ct))
            return Fail<ClosureChange>(409,"closure_exists","Đã có ngày đóng cửa đang hiệu lực.");
        var old = await db.CalendarClosures.AsNoTracking().Where(x=>x.CancelledAtUtc==null).ToArrayAsync(ct);
        var row = new CalendarClosure { WardCode=ward, ClosureDate=input.Date, Reason=input.Reason.Trim(), CreatedBy=a.Id, CreatedByName=ActorName(a), WardName=wardName, CreatedAtUtc=now,
            EffectiveFromUtc=input.Date==today ? now : DateTime.SpecifyKind(input.Date.ToDateTime(TimeOnly.MinValue).AddHours(-7),DateTimeKind.Utc) };
        db.CalendarClosures.Add(row);
        var count = await Reschedule(a,row,old,old.Append(row).ToArray(),now,false,ct);
        // WF-WS-15: ca chưa bắt đầu trong ngày đóng cửa bị hủy để không còn nhận hồ sơ/tính giờ.
        if (ward is not null) await StaffingLocks.Ward(db, ward, ct);
        var cancelledShifts = await ShiftAutoCancel.ForClosureAsync(db, row, a.Id, now, ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return WorkflowResult<ClosureChange>.Ok(new(ClosureDto.From(row),count,cancelledShifts));
    }
    public async Task<WorkflowResult<ClosureChange>> Cancel(CalendarActor a, Guid id, ClosureCancelInput input, CancellationToken ct)
    {
        if (!a.CanManageNational && !(a.CanManageWard && Ward(a))) return Fail<ClosureChange>(403,"forbidden","Không có quyền hủy lịch.");
        if (!Reason(input.Reason)) return Fail<ClosureChange>(400,"reason_required","Cần lý do từ 1 đến 500 ký tự.");
        await using var tx = await db.Database.BeginTransactionAsync(ct); await CalendarLocks.Write(db,ct);
        var row = await db.CalendarClosures.SingleOrDefaultAsync(x=>x.Id==id,ct);
        if (row is null) return Fail<ClosureChange>(404,"not_found","Không tìm thấy ngày đóng cửa.");
        if (row.WardCode is null ? !a.CanManageNational : !a.CanManageWard || row.WardCode != a.WardCode)
            return Fail<ClosureChange>(403,"forbidden","Không được hủy lịch ngoài phạm vi quản lý.");
        var now = clock.GetUtcNow().UtcDateTime;
        if (row.CancelledAtUtc != null) return Fail<ClosureChange>(409,"closure_cancelled","Ngày đóng cửa đã hủy.");
        if (row.ClosureDate <= DateOnly.FromDateTime(now.AddHours(7))) return Fail<ClosureChange>(409,"closure_started","Chỉ hủy được ngày chưa bắt đầu.");
        var old = await db.CalendarClosures.AsNoTracking().Where(x=>x.CancelledAtUtc==null).ToArrayAsync(ct);
        var count = await Reschedule(a,row,old,old.Where(x=>x.Id!=id).ToArray(),now,true,ct);
        row.CancelledBy=a.Id; row.CancelledByName=ActorName(a); row.CancelledAtUtc=now; row.CancellationReason=input.Reason.Trim();
        if (row.WardCode is not null) await StaffingLocks.Ward(db, row.WardCode, ct);
        var restoredShifts = await ShiftAutoCancel.RestoreForClosureAsync(db, row.Id, now, ct);
        await db.SaveChangesAsync(ct); await tx.CommitAsync(ct);
        return WorkflowResult<ClosureChange>.Ok(new(ClosureDto.From(row),count,0,restoredShifts));
    }
    private async Task<int> Reschedule(CalendarActor actor, CalendarClosure closure, CalendarClosure[] before, CalendarClosure[] after, DateTime now, bool cancel, CancellationToken ct)
    {
        // Exclusive calendar lock serializes writes and prevents submit/resubmit reading stale calendars.
        var query = closure.WardCode is null
            ? (db.Database.IsRelational()
                ? db.Applications.FromSqlRaw("SELECT * FROM applications WHERE deadline_status = 'KNOWN' AND due_at_utc IS NOT NULL AND documents_ready_at IS NULL AND status IN ('SUBMITTED','UNDER_REVIEW','NEED_REVISION') ORDER BY id FOR UPDATE")
                : db.Applications.Where(a => a.DeadlineStatus == "KNOWN" && a.DueAtUtc != null && a.DocumentsReadyAt == null && (a.Status == "SUBMITTED" || a.Status == "UNDER_REVIEW" || a.Status == "NEED_REVISION")).OrderBy(a => a.Id))
            : (db.Database.IsRelational()
                ? db.Applications.FromSqlInterpolated($"SELECT * FROM applications WHERE ward_code={closure.WardCode} AND deadline_status = 'KNOWN' AND due_at_utc IS NOT NULL AND documents_ready_at IS NULL AND status IN ('SUBMITTED','UNDER_REVIEW','NEED_REVISION') ORDER BY id FOR UPDATE")
                : db.Applications.Where(a => a.WardCode == closure.WardCode && a.DeadlineStatus == "KNOWN" && a.DueAtUtc != null && a.DocumentsReadyAt == null && (a.Status == "SUBMITTED" || a.Status == "UNDER_REVIEW" || a.Status == "NEED_REVISION")).OrderBy(a => a.Id));
        var rows = await query.ToArrayAsync(ct);
        var count=0;
        foreach(var app in rows)
        {
            var old = before.Where(x=>x.WardCode==null || x.WardCode==app.WardCode).Select(x=>x.Interval()).ToArray();
            var next = after.Where(x=>x.WardCode==null || x.WardCode==app.WardCode).Select(x=>x.Interval()).ToArray();
            if(ReviewDeadline.Recalculate(app,now,actor.Id,closure.Id,old,next,cancel)) { count++; app.UpdatedAt=now; }
        }
        return count;
    }
}
