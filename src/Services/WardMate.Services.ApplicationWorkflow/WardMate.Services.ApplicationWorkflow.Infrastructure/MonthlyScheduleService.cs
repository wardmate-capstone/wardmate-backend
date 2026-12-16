using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;

namespace WardMate.Services.ApplicationWorkflow.Infrastructure;

public sealed class MonthlyScheduleService(WorkflowDbContext db, TimeProvider clock, IDispatchDirectory directory) : IMonthlySchedules
{
    public const int MaxMonthlySlots = 2000;
    private static readonly TimeSpan Zone = TimeSpan.FromHours(7);
    private static WorkflowResult<object> Ok(object value) => WorkflowResult<object>.Ok(value);
    private static WorkflowResult<object> Fail(int status,string code,string message) => WorkflowResult<object>.Fail(status,"schedule."+code,message);
    private static WorkflowResult<object> Forbidden() => Fail(403,"forbidden","Không có quyền thao tác lịch phường.");
    private static WorkflowResult<object> Conflict() => Fail(409,"changed","Ca hoặc lịch đã thay đổi; hãy tải lại.");
    private static bool Manager(ReviewActor a)=>a.IsManager && !string.IsNullOrWhiteSpace(a.WardCode);
    private static bool Officer(ReviewActor a)=>a.CanMutate && !string.IsNullOrWhiteSpace(a.WardCode);
    private static bool ValidMonth(DateOnly m)=>m.Day==1 && m.Year is >=2000 and <=2099;
    private static DateTime Utc(DateOnly day,TimeOnly time=default)=>new DateTimeOffset(day.ToDateTime(time),Zone).UtcDateTime;
    private static DateOnly LocalDay(DateTimeOffset time)=>DateOnly.FromDateTime(time.ToOffset(Zone).DateTime);
    private static bool Reason(string? reason)=>!string.IsNullOrWhiteSpace(reason) && reason.Trim().Length<=2000;
    private static bool Range(DateTimeOffset from,DateTimeOffset to)=>to>from && to-from<=TimeSpan.FromHours(24);
    private DateTime Now=>clock.GetUtcNow().UtcDateTime;
    private IQueryable<OfficerShift> Official(string ward,DateOnly month) => db.Shifts.Where(x=>x.WardCode==ward &&
        x.StartsAtUtc>=Utc(month,default) && x.StartsAtUtc<Utc(month.AddMonths(1),default) && x.CancelledAtUtc==null);
    private static ScheduleSlot Slot(OfficerShift s)=>new(s.Id,s.OfficerId,new(s.StartsAtUtc),new(s.EndsAtUtc),s.Version);
    private static ScheduleSlot[] Slots(ScheduleRevision r)=>JsonSerializer.Deserialize<ScheduleSlot[]>(r.SlotsJson)!;
    private static string Fingerprint(IEnumerable<ScheduleSlot> slots)=>Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
        slots.OrderBy(s=>s.ShiftId).Select(s=>new {s.ShiftId,s.OfficerId,Start=s.StartsAt.UtcTicks,End=s.EndsAt.UtcTicks,s.ShiftVersion}))));
    private static bool Same(ScheduleSlot s,OfficerShift o)=>s.OfficerId==o.OfficerId && s.StartsAt.UtcDateTime==o.StartsAtUtc && s.EndsAt.UtcDateTime==o.EndsAtUtc && s.ShiftVersion==o.Version;
    private static MonthlyRevisionView Revision(ScheduleRevision r)=>new(r.Id,r.Month,r.Status,r.Version,r.BaseFingerprint,r.ActorId,r.Reason,r.PublishedAtUtc,Slots(r));
    private static bool Eligible(DispatchOfficer officer,string ward)=>officer.IsActive && officer.WardCode==ward &&
        officer.Roles.Contains("FRONT_DESK_OFFICER") && !officer.Roles.Contains("MANAGER");
    public async Task<WorkflowResult<object>> Month(ReviewActor a,DateOnly month,CancellationToken ct)
    {
        if(!Manager(a) && !Officer(a)) return Forbidden();
        if(!ValidMonth(month)) return Fail(400,"month","Dùng ngày đầu tháng.");
        var ward=a.WardCode!;
        var rows=await Official(ward,month).AsNoTracking().Where(x=>a.IsManager || x.OfficerId==a.Id).OrderBy(x=>x.StartsAtUtc).ToArrayAsync(ct);
        var slots=rows.Select(Slot).ToArray();
        var signature=Fingerprint(slots);
        var draft=a.IsManager ? await db.ScheduleRevisions.AsNoTracking().SingleOrDefaultAsync(x=>x.WardCode==ward && x.Month==month && x.Status=="DRAFT",ct) : null;
        var leaves=await db.Leaves.AsNoTracking().Where(x=>x.WardCode==ward && x.Status=="APPROVED" && (a.IsManager || x.OfficerId==a.Id) &&
            x.StartsAtUtc<Utc(month.AddMonths(1),default) && x.EndsAtUtc>Utc(month,default)).Select(x=>new ScheduleLeaveView(x.Id,x.OfficerId,x.StartsAtUtc,x.EndsAtUtc)).ToArrayAsync(ct);
        var closures=await db.CalendarClosures.AsNoTracking().Where(x=>(x.WardCode==null || x.WardCode==ward) && x.CancelledAtUtc==null &&
            x.ClosureDate>=month && x.ClosureDate<month.AddMonths(1)).Select(x=>new ScheduleClosureView(x.Id,x.ClosureDate,x.WardCode)).ToArrayAsync(ct);
        var receipts=await db.ScheduleReceipts.AsNoTracking().Where(x=>x.WardCode==ward && x.Month==month && (a.IsManager || x.OfficerId==a.Id)).ToArrayAsync(ct);
        // WF-WS-17: lịch Manager công bố có hiệu lực ngay, cán bộ không phải xác nhận. Không có biên nhận thì coi như đã nhận
        // tại thời điểm công bố gần nhất của tháng (hoặc lúc ca được tạo nếu ca thêm lẻ).
        var publishedAt=await db.ScheduleRevisions.AsNoTracking().Where(x=>x.WardCode==ward && x.Month==month && x.Status=="PUBLISHED")
            .MaxAsync(x=>(DateTime?)x.PublishedAtUtc,ct);
        var confirmations=slots.GroupBy(x=>x.OfficerId).Select(g=>
        {
            var receipt=receipts.FirstOrDefault(r=>r.OfficerId==g.Key && r.Fingerprint==Fingerprint(g));
            if(receipt!=null) return new ScheduleReceiptView(g.Key,receipt.ConfirmedAtUtc);
            var created=rows.Where(r=>r.OfficerId==g.Key).Max(r=>r.CreatedAtUtc);
            return new ScheduleReceiptView(g.Key,publishedAt is {} p && p>created ? p : created,AutoConfirmed:true);
        }).ToArray();
        return Ok(new MonthlyView(month,slots,signature,draft==null?null:Revision(draft),leaves,closures,confirmations));
    }
    // Ca có giờ kết thúc nhỏ hơn giờ bắt đầu được hiểu là vắt qua nửa đêm.
    private static double WeekEntryHours(WeekEntry e)=>(e.End>e.Start?e.End-e.Start:e.End-e.Start+TimeSpan.FromHours(24)).TotalHours;
    public async Task<WorkflowResult<object>> Week(ReviewActor a,WeekEdit? edit,CancellationToken ct)
    {
        if(!Manager(a)) return Forbidden();
        await using var tx=await db.Database.BeginTransactionAsync(ct); await StaffingLocks.Ward(db,a.WardCode!,ct);
        var w=await db.WeekPatterns.SingleOrDefaultAsync(x=>x.WardCode==a.WardCode,ct);
        if(edit!=null)
        {
            if(edit.ExpectedVersion!=(w?.Version??0)) return Conflict();
            if(edit.Entries==null || edit.Entries.Length>200 || edit.Entries.Any(x=>x==null || x.OfficerId==Guid.Empty || !Enum.IsDefined(x.Day) || x.Start==x.End))
                return Fail(400,"invalid_week","Mẫu tuần không hợp lệ hoặc quá 200 dòng.");
            if(edit.Entries.GroupBy(x=>(x.OfficerId,x.Day)).Any(g=>g.Count()>ShiftDurationRules.MaxDailyShifts))
                return Fail(400,"daily_shift_limit_exceeded",$"Mỗi cán bộ chỉ được xếp tối đa {ShiftDurationRules.MaxDailyShifts} ca làm mỗi ngày.");
            if(edit.Entries.GroupBy(x=>(x.OfficerId,x.Day)).Any(g=>g.Sum(e=>WeekEntryHours(e))>ShiftDurationRules.MaximumDailyDuration.TotalHours))
                return Fail(400,"daily_hours_exceeded","Tổng thời lượng ca của một cán bộ trong một ngày không được vượt quá 8 giờ.");
            if(edit.Entries.GroupBy(x=>x.OfficerId).Any(g=>g.Sum(e=>WeekEntryHours(e))>ShiftDurationRules.MaximumWeeklyDuration.TotalHours))
                return Fail(400,"weekly_hours_exceeded","Tổng thời lượng ca của một cán bộ trong mẫu tuần không được vượt quá 48 giờ.");
            if(w==null){w=new WeekPattern {WardCode=a.WardCode!};db.WeekPatterns.Add(w);}
            w.Version++; w.EntriesJson=JsonSerializer.Serialize(edit.Entries); await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return Ok(new WeekView(w?.Version??0,JsonSerializer.Deserialize<WeekEntry[]>(w?.EntriesJson??"[]")!));
    }
    public async Task<WorkflowResult<object>> Preview(ReviewActor a,DateOnly month,DateOnly? copyFrom,CancellationToken ct)
    {
        if(!Manager(a)) return Forbidden();
        if(!ValidMonth(month) || copyFrom is {} src && (!ValidMonth(src) || src==month)) return Fail(400,"month","Tháng nguồn/đích không hợp lệ.");
        var current=(await Official(a.WardCode!,month).AsNoTracking().ToArrayAsync(ct)).Select(Slot).ToArray();
        var generated=new List<ScheduleSlot>();
        var closures=await db.CalendarClosures.AsNoTracking().Where(x=>(x.WardCode==a.WardCode || x.WardCode==null) && x.CancelledAtUtc==null &&
            x.ClosureDate>=month && x.ClosureDate<=month.AddMonths(1)).Select(x=>x.ClosureDate).Distinct().ToArrayAsync(ct);
        void Generate(Guid officer,DateTime start,DateTime end)
        {
            if(start<=Now || ClosureHit(start,end,closures)) return;
            if(!Range(start,end)) return;
            if(!current.Concat(generated).Any(x=>x.OfficerId==officer && x.StartsAt==start && x.EndsAt==end))
                generated.Add(new(Guid.NewGuid(),officer,start,end));
        }
        if(copyFrom is {} source)
        {
            var original=await Official(a.WardCode!,source).AsNoTracking().ToArrayAsync(ct);
            foreach(var shift in original)
            {
                var local=new DateTimeOffset(shift.StartsAtUtc).ToOffset(Zone);
                if(local.Day>DateTime.DaysInMonth(month.Year,month.Month)) continue;
                var start=Utc(month.AddDays(local.Day-1),TimeOnly.FromDateTime(local.DateTime));
                Generate(shift.OfficerId,start,start+(shift.EndsAtUtc-shift.StartsAtUtc));
            }
        }
        else
        {
            var w=await db.WeekPatterns.AsNoTracking().SingleOrDefaultAsync(x=>x.WardCode==a.WardCode,ct);
            var entries=JsonSerializer.Deserialize<WeekEntry[]>(w?.EntriesJson??"[]")!;
            for(var day=month;day<month.AddMonths(1);day=day.AddDays(1))
                foreach(var e in entries.Where(x=>x.Day==day.DayOfWeek))
                    Generate(e.OfficerId,Utc(day,e.Start),Utc(e.End<=e.Start?day.AddDays(1):day,e.End));
        }
        var slots=current.Concat(generated).ToArray();
        if(slots.Length>MaxMonthlySlots) return Fail(400,"batch_limit",$"Mỗi tháng tối đa {MaxMonthlySlots} ca.");
        var conflicts=await Conflicts(a.WardCode!,month,slots,current,ct);
        return Ok(new PreviewView(month,slots,closures,conflicts,Fingerprint(current)));
    }
    public async Task<WorkflowResult<object>> BulkAssign(ReviewActor a, BulkScheduleInput input, string token, CancellationToken ct)
    {
        if (!Manager(a)) return Forbidden();
        var (validated, inputError) = ValidateBulkInput(input);
        if (inputError is not null) return inputError;

        var allOfficers = await directory.Officers(token, ct);
        var (targets, targetError) = ResolveBulkOfficers(allOfficers, a.WardCode!, input);
        if (targetError is not null) return targetError;

        await using var tx = input.SaveDraft ? await db.Database.BeginTransactionAsync(ct) : null;
        if (input.SaveDraft) await StaffingLocks.Ward(db, a.WardCode!, ct);

        var ward = a.WardCode!;
        var month = validated.Month;
        var currentOfficial = (await Official(ward, month).AsNoTracking().ToArrayAsync(ct)).Select(Slot).ToArray();
        var signature = Fingerprint(currentOfficial);
        var existingDraft = input.SaveDraft
            ? await db.ScheduleRevisions.SingleOrDefaultAsync(x => x.WardCode == ward && x.Month == month && x.Status == "DRAFT", ct)
            : await db.ScheduleRevisions.AsNoTracking().SingleOrDefaultAsync(x => x.WardCode == ward && x.Month == month && x.Status == "DRAFT", ct);
        var currentDraftVersion = existingDraft?.Version ?? 0;

        if (input.SaveDraft)
        {
            if (currentDraftVersion != input.ExpectedVersion) return Conflict();
            if (!string.IsNullOrWhiteSpace(input.BaseFingerprint) && !string.Equals(signature, input.BaseFingerprint, StringComparison.Ordinal))
                return Conflict();
        }

        var baseSlots = existingDraft is not null && string.Equals(existingDraft.BaseFingerprint, signature, StringComparison.Ordinal)
            ? Slots(existingDraft)
            : currentOfficial;

        var closures = await db.CalendarClosures.AsNoTracking()
            .Where(x => (x.WardCode == ward || x.WardCode == null) && x.CancelledAtUtc == null && x.ClosureDate >= month && x.ClosureDate < month.AddMonths(1))
            .Select(x => x.ClosureDate).Distinct().OrderBy(x => x).ToArrayAsync(ct);

        var (firstWeekStart, lastWeekEnd) = BoundaryWeeks(month);
        var outside = await db.Shifts.AsNoTracking()
            .Where(x => x.WardCode == ward && x.CancelledAtUtc == null &&
                (x.StartsAtUtc < Utc(month, default) || x.StartsAtUtc >= Utc(month.AddMonths(1), default)) &&
                x.EndsAtUtc > Utc(firstWeekStart, default) && x.StartsAtUtc < Utc(lastWeekEnd, default))
            .ToArrayAsync(ct);

        var leaves = await db.Leaves.AsNoTracking()
            .Where(x => x.WardCode == ward && x.Status == "APPROVED" &&
                x.EndsAtUtc > Utc(month, default) && x.StartsAtUtc < Utc(month.AddMonths(1).AddDays(1), default))
            .ToArrayAsync(ct);

        var candidateDays = BuildValidBulkDays(month, validated.ActiveDays, validated.Shifts, closures);
        var workingSlots = new List<ScheduleSlot>(baseSlots);
        var summaries = new List<BulkOfficerSummary>(targets.Length);
        var totalAddedDays = 0;
        var totalAddedShifts = 0;

        foreach (var officer in targets)
        {
            var officerIntervals = workingSlots
                .Where(s => s.OfficerId == officer.Id)
                .Select(s => new ShiftDurationRules.Interval(s.ShiftId, s.OfficerId, s.StartsAt.UtcDateTime, s.EndsAt.UtcDateTime))
                .Concat(outside.Where(o => o.OfficerId == officer.Id)
                    .Select(o => new ShiftDurationRules.Interval(o.Id, o.OfficerId, o.StartsAtUtc, o.EndsAtUtc)))
                .ToList();
            var existingDays = workingSlots
                .Where(s => s.OfficerId == officer.Id)
                .Select(s => LocalDay(s.StartsAt))
                .ToHashSet();
            var officerLeaves = leaves.Where(l => l.OfficerId == officer.Id).ToArray();

            var addedDays = 0;
            var addedShifts = 0;
            var skippedConflictDays = 0;
            var skippedWeeklyLimitDays = 0;

            foreach (var day in candidateDays)
            {
                var shift1Start = Utc(day, validated.Shifts[0].Start);
                var shift1End = Utc(day, validated.Shifts[0].End);
                var shift2Start = Utc(day, validated.Shifts[1].Start);
                var shift2End = Utc(day, validated.Shifts[1].End);

                var hasConflict = existingDays.Contains(day) || officerLeaves.Any(l =>
                    (l.StartsAtUtc < shift1End && l.EndsAtUtc > shift1Start) ||
                    (l.StartsAtUtc < shift2End && l.EndsAtUtc > shift2Start));
                if (hasConflict)
                {
                    skippedConflictDays++;
                    continue;
                }

                var newIntervals = new[]
                {
                    new ShiftDurationRules.Interval(Guid.NewGuid(), officer.Id, shift1Start, shift1End),
                    new ShiftDurationRules.Interval(Guid.NewGuid(), officer.Id, shift2Start, shift2End)
                };

                if (ShiftDurationRules.CheckWeeklyMaximum(officerIntervals.Concat(newIntervals), [ShiftDurationRules.WeekStart(day)]) is not null)
                {
                    skippedWeeklyLimitDays++;
                    continue;
                }

                if (workingSlots.Count + newIntervals.Length > MaxMonthlySlots)
                    return Fail(400, "batch_limit", $"Mỗi tháng tối đa {MaxMonthlySlots} ca.");

                foreach (var interval in newIntervals)
                {
                    workingSlots.Add(new ScheduleSlot(interval.ShiftId, officer.Id, new DateTimeOffset(interval.StartsAtUtc, TimeSpan.Zero), new DateTimeOffset(interval.EndsAtUtc, TimeSpan.Zero)));
                    officerIntervals.Add(interval);
                }

                existingDays.Add(day);
                addedDays++;
                addedShifts += newIntervals.Length;
            }

            totalAddedDays += addedDays;
            totalAddedShifts += addedShifts;
            summaries.Add(new BulkOfficerSummary(
                officer.Id,
                officer.FullName,
                addedDays,
                addedShifts,
                skippedConflictDays + skippedWeeklyLimitDays,
                FormatBulkOfficerStatus(addedDays, addedShifts, skippedConflictDays, skippedWeeklyLimitDays)));
        }

        var workingSlotsArray = workingSlots.ToArray();
        MonthlyRevisionView? savedDraft = null;

        if (input.SaveDraft)
        {
            if (totalAddedShifts == 0)
                return Fail(409, "no_slots_added", "Không có ngày trống phù hợp để thêm ca cho các cán bộ đã chọn.");

            var errors = await Conflicts(ward, month, workingSlotsArray, currentOfficial, ct);
            if (errors.Count != 0)
                return WorkflowResult<object>.Fail(409, "schedule.conflicts", "Cần sửa các ca bị xung đột.", errors.ToArray());

            if (existingDraft is null)
            {
                existingDraft = new ScheduleRevision { WardCode = ward, Month = month, Version = 0 };
                db.ScheduleRevisions.Add(existingDraft);
            }

            existingDraft.ActorId = a.Id;
            existingDraft.Reason = validated.Reason;
            existingDraft.BaseFingerprint = signature;
            existingDraft.Version++;
            existingDraft.SlotsJson = JsonSerializer.Serialize(workingSlotsArray);
            await db.SaveChangesAsync(ct);
            await tx!.CommitAsync(ct);

            savedDraft = Revision(existingDraft);
            currentDraftVersion = existingDraft.Version;
        }

        return Ok(new BulkScheduleResult(
            month,
            signature,
            currentDraftVersion,
            totalAddedDays,
            totalAddedShifts,
            summaries.ToArray(),
            workingSlotsArray,
            closures,
            savedDraft));
    }

    private static (DateOnly FirstWeekStart, DateOnly LastWeekEnd) BoundaryWeeks(DateOnly month) =>
        (ShiftDurationRules.WeekStart(month), ShiftDurationRules.WeekStart(month.AddMonths(1).AddDays(-1)).AddDays(7));

    private ((DateOnly Month, BulkShiftWindow[] Shifts, HashSet<DayOfWeek> ActiveDays, string Reason) Value, WorkflowResult<object>? Error) ValidateBulkInput(BulkScheduleInput? input)
    {
        if (input is null || input.Year is < 2000 or > 2099 || input.Month is < 1 or > 12)
            return (default, Fail(400, "invalid_month", "Năm phải từ 2000–2099 và tháng phải từ 1–12."));

        var month = new DateOnly(input.Year, input.Month, 1);
        if (input.Shifts is null || input.Shifts.Length != ShiftDurationRules.MaxDailyShifts || input.Shifts.Any(s => s is null))
            return (default, Fail(400, "invalid_shifts", $"Cần cấu hình đúng {ShiftDurationRules.MaxDailyShifts} ca làm việc mỗi ngày."));

        if (input.Shifts.Any(s => s.End <= s.Start))
            return (default, Fail(400, "invalid_shift_time", "Giờ kết thúc của mỗi ca phải lớn hơn giờ bắt đầu trong ngày."));

        var ordered = input.Shifts.OrderBy(s => s.Start).ToArray();
        if (ordered[0].End > ordered[1].Start)
            return (default, Fail(400, "shift_overlap", "Thời gian của 2 ca không được chồng chéo lên nhau."));

        var totalDuration = (ordered[0].End - ordered[0].Start) + (ordered[1].End - ordered[1].Start);
        if (totalDuration > ShiftDurationRules.MaximumDailyDuration)
            return (default, Fail(400, "daily_hours_exceeded", "Tổng thời lượng của 2 ca không được vượt quá 8 giờ mỗi ngày."));

        HashSet<DayOfWeek> activeDays;
        if (input.DaysOfWeek is null || input.DaysOfWeek.Length == 0)
        {
            activeDays = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];
        }
        else
        {
            if (input.DaysOfWeek.Any(d => !Enum.IsDefined(d)))
                return (default, Fail(400, "invalid_days", "Danh sách ngày làm việc trong tuần không hợp lệ."));
            activeDays = input.DaysOfWeek.ToHashSet();
        }

        if (input.ApplyToAllOfficers == false && (input.OfficerIds is null || input.OfficerIds.Length == 0))
            return (default, Fail(400, "no_officers_selected", "Vui lòng chọn ít nhất một cán bộ để xếp lịch."));

        if (input.OfficerIds is not null && input.OfficerIds.Any(id => id == Guid.Empty))
            return (default, Fail(400, "invalid_officers", "Mã cán bộ không hợp lệ."));

        var reason = string.IsNullOrWhiteSpace(input.Reason)
            ? $"Xếp lịch hàng loạt tháng {input.Month:D2}/{input.Year}"
            : input.Reason.Trim();
        if (reason.Length > 2000)
            return (default, Fail(400, "invalid_input", "Lý do không được vượt quá 2000 ký tự."));

        return ((month, ordered, activeDays, reason), null);
    }

    private static (DispatchOfficer[] Targets, WorkflowResult<object>? Error) ResolveBulkOfficers(
        DispatchOfficer[] allOfficers,
        string ward,
        BulkScheduleInput input)
    {
        var eligible = allOfficers
            .Where(o => Eligible(o, ward))
            .OrderBy(o => o.FullName ?? "", StringComparer.OrdinalIgnoreCase)
            .ThenBy(o => o.Id)
            .ToArray();

        var selectAll = input.ApplyToAllOfficers ?? (input.OfficerIds is null || input.OfficerIds.Length == 0);
        if (selectAll)
        {
            return eligible.Length == 0
                ? ([], Fail(422, "no_eligible_officers", "Phường chưa có cán bộ đủ điều kiện để xếp lịch."))
                : (eligible, null);
        }

        var eligibleMap = eligible.ToDictionary(o => o.Id);
        var requested = input.OfficerIds!.Distinct().ToArray();
        var resolved = new List<DispatchOfficer>(requested.Length);
        foreach (var id in requested)
        {
            if (!eligibleMap.TryGetValue(id, out var officer))
                return ([], Fail(422, "officer_ineligible", "Có cán bộ không thuộc phường hoặc không đủ điều kiện xếp lịch."));
            resolved.Add(officer);
        }

        return (resolved.ToArray(), null);
    }

    private List<DateOnly> BuildValidBulkDays(
        DateOnly month,
        HashSet<DayOfWeek> activeDays,
        BulkShiftWindow[] orderedShifts,
        DateOnly[] closures)
    {
        var result = new List<DateOnly>();
        for (var day = month; day < month.AddMonths(1); day = day.AddDays(1))
        {
            if (!activeDays.Contains(day.DayOfWeek)) continue;
            var firstStart = Utc(day, orderedShifts[0].Start);
            var secondEnd = Utc(day, orderedShifts[1].End);
            if (firstStart <= Now || ClosureHit(firstStart, secondEnd, closures)) continue;
            result.Add(day);
        }
        return result;
    }

    private static string FormatBulkOfficerStatus(int addedDays, int addedShifts, int skippedConflictDays, int skippedWeeklyLimitDays)
    {
        if (addedDays == 0)
        {
            if (skippedConflictDays > 0) return "Không thêm: đã có lịch hoặc nghỉ";
            if (skippedWeeklyLimitDays > 0) return "Không thêm: đã đủ 48 giờ/tuần";
            return "Không có ngày trống phù hợp trong tháng";
        }

        var skippedTotal = skippedConflictDays + skippedWeeklyLimitDays;
        return skippedTotal > 0
            ? $"Đã xếp {addedDays} ngày ({addedShifts} ca), bỏ qua {skippedTotal} ngày"
            : $"Đã xếp {addedDays} ngày ({addedShifts} ca)";
    }
    private static bool ClosureHit(DateTime start,DateTime end,IEnumerable<DateOnly> closures)=>
        closures.Any(day=>start<Utc(day.AddDays(1)) && end>Utc(day));
    private async Task<List<string>> Conflicts(string ward,DateOnly month,ScheduleSlot[] slots,ScheduleSlot[] current,CancellationToken ct)
    {
        var errors=new List<string>();
        if(slots.Any(x=>x==null || x.ShiftId==Guid.Empty || x.OfficerId==Guid.Empty || !Range(x.StartsAt,x.EndsAt) ||
            LocalDay(x.StartsAt)<month || LocalDay(x.StartsAt)>=month.AddMonths(1)) || slots.Select(x=>x.ShiftId).Distinct().Count()!=slots.Length)
        { errors.Add("INVALID_SLOT");return errors; }
        var firstWeekStart = ShiftDurationRules.WeekStart(month);
        var lastWeekEnd = ShiftDurationRules.WeekStart(month.AddMonths(1).AddDays(-1)).AddDays(7);
        var outside=await db.Shifts.AsNoTracking().Where(x=>x.WardCode==ward && x.CancelledAtUtc==null &&
            (x.StartsAtUtc<Utc(month,default) || x.StartsAtUtc>=Utc(month.AddMonths(1),default)) &&
            x.EndsAtUtc>Utc(firstWeekStart,default) && x.StartsAtUtc<Utc(lastWeekEnd,default)).ToArrayAsync(ct);
        var leaves=await db.Leaves.AsNoTracking().Where(x=>x.WardCode==ward && x.Status=="APPROVED" &&
            x.EndsAtUtc>Utc(month,default) && x.StartsAtUtc<Utc(month.AddMonths(1).AddDays(1),default)).ToArrayAsync(ct);
        foreach(var s in slots)
        {
            if(slots.Any(o=>o.ShiftId!=s.ShiftId && o.OfficerId==s.OfficerId && o.StartsAt<s.EndsAt && o.EndsAt>s.StartsAt) ||
                outside.Any(o=>o.OfficerId==s.OfficerId && o.StartsAtUtc<s.EndsAt.UtcDateTime && o.EndsAtUtc>s.StartsAt.UtcDateTime))
                errors.Add($"SHIFT_OVERLAP:{s.ShiftId}");
            if(current.Contains(s)) continue;
            if(s.StartsAt<=Now || leaves.Any(l=>l.OfficerId==s.OfficerId && l.StartsAtUtc<s.EndsAt.UtcDateTime && l.EndsAtUtc>s.StartsAt.UtcDateTime))
                errors.Add($"PAST_OR_APPROVED_LEAVE:{s.ShiftId}");
        }
        if(current.Any(s=>s.StartsAt<=Now && !slots.Contains(s))) errors.Add("PAST_SHIFT_CHANGED");
        ValidateShiftDurationRules(slots, current, outside, errors);
        return errors;
    }

    private static void ValidateShiftDurationRules(
        ScheduleSlot[] slots,
        ScheduleSlot[] current,
        OfficerShift[] outside,
        List<string> errors)
    {
        static bool SameDaySlots(IEnumerable<ScheduleSlot> a, IEnumerable<ScheduleSlot> b)
        {
            var left = a.OrderBy(x => x.StartsAt).ThenBy(x => x.EndsAt).ThenBy(x => x.ShiftId).ToArray();
            var right = b.OrderBy(x => x.StartsAt).ThenBy(x => x.EndsAt).ThenBy(x => x.ShiftId).ToArray();
            return left.Length == right.Length && left.Zip(right).All(p =>
                p.First.ShiftId == p.Second.ShiftId &&
                p.First.StartsAt.UtcDateTime == p.Second.StartsAt.UtcDateTime &&
                p.First.EndsAt.UtcDateTime == p.Second.EndsAt.UtcDateTime);
        }

        var currentByOfficerDay = current.ToLookup(s => (s.OfficerId, Day: LocalDay(s.StartsAt)));
        var slotsByOfficerDay = slots.ToLookup(s => (s.OfficerId, Day: LocalDay(s.StartsAt)));
        foreach (var group in slotsByOfficerDay)
        {
            // Giữ nguyên các ngày không bị sửa (ví dụ ca quá khứ hoặc ngày đã có ca nghỉ được duyệt)
            if (SameDaySlots(group, currentByOfficerDay[group.Key])) continue;
            var dayIntervals = group
                .Select(s => new ShiftDurationRules.Interval(s.ShiftId, s.OfficerId, s.StartsAt.UtcDateTime, s.EndsAt.UtcDateTime))
                .ToArray();
            if (ShiftDurationRules.CheckDailyMaxShifts(dayIntervals) is { } limitDay)
                errors.Add($"DAILY_SHIFT_LIMIT_EXCEEDED:{group.Key.OfficerId}:{limitDay.Day:yyyy-MM-dd}");
            var failure = ShiftDurationRules.CheckDailyMaximum(dayIntervals);
            if (failure is { } day) errors.Add($"DAILY_HOURS_EXCEEDED:{group.Key.OfficerId}:{day.Day:yyyy-MM-dd}");
        }

        var slotsByOfficer = slots.ToLookup(s => s.OfficerId);
        var currentSet = current
            .Select(c => (c.ShiftId, c.OfficerId, Start: c.StartsAt.UtcDateTime, End: c.EndsAt.UtcDateTime))
            .ToHashSet();
        var outsideByOfficer = outside.ToLookup(o => o.OfficerId);
        foreach (var group in slotsByOfficer)
        {
            var officerId = group.Key;
            var changedSlots = group
                .Where(s => !currentSet.Contains((s.ShiftId, s.OfficerId, s.StartsAt.UtcDateTime, s.EndsAt.UtcDateTime)))
                .ToArray();
            if (changedSlots.Length == 0) continue;
            var affectedWeeks = changedSlots
                .SelectMany(s => ShiftDurationRules.CoveredWeeks(s.StartsAt.UtcDateTime, s.EndsAt.UtcDateTime))
                .Distinct();
            var allOfficerShifts = group
                .Select(s => new ShiftDurationRules.Interval(s.ShiftId, s.OfficerId, s.StartsAt.UtcDateTime, s.EndsAt.UtcDateTime))
                .Concat(outsideByOfficer[officerId].Select(o => new ShiftDurationRules.Interval(o.Id, o.OfficerId, o.StartsAtUtc, o.EndsAtUtc)));
            foreach (var weekStart in affectedWeeks.OrderBy(x => x))
            {
                if (ShiftDurationRules.CheckWeeklyMaximum(allOfficerShifts, [weekStart]) is not null)
                    errors.Add($"WEEKLY_HOURS_EXCEEDED:{officerId}:{weekStart:yyyy-MM-dd}");
            }
        }
    }
    public async Task<WorkflowResult<object>> Draft(ReviewActor a,DateOnly month,ScheduleDraftInput input,CancellationToken ct)
    {
        if(!Manager(a)) return Forbidden();
        if(!ValidMonth(month) || input.Slots==null || input.Slots.Length>MaxMonthlySlots || !Reason(input.Reason)) return Fail(400,"invalid_input","Kiểm tra tháng, lý do và số lượng ca.");
        await using var tx=await db.Database.BeginTransactionAsync(ct); await StaffingLocks.Ward(db,a.WardCode!,ct);
        var current=(await Official(a.WardCode!,month).AsNoTracking().ToArrayAsync(ct)).Select(Slot).ToArray();
        var signature=Fingerprint(current);
        if(signature!=input.BaseFingerprint) return Conflict();
        var d=await db.ScheduleRevisions.SingleOrDefaultAsync(x=>x.WardCode==a.WardCode && x.Month==month && x.Status=="DRAFT",ct);
        if((d?.Version??0)!=input.ExpectedVersion) return Conflict();
        var errors=await Conflicts(a.WardCode!,month,input.Slots,current,ct);
        if(errors.Count!=0) return WorkflowResult<object>.Fail(409,"schedule.conflicts","Cần sửa các ca bị xung đột.",errors.ToArray());
        if(d==null){d=new ScheduleRevision { WardCode=a.WardCode!,Month=month,Version=0 };db.ScheduleRevisions.Add(d);}
        d.ActorId=a.Id;d.Reason=input.Reason.Trim();d.BaseFingerprint=signature;d.Version++;d.SlotsJson=JsonSerializer.Serialize(input.Slots);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Ok(Revision(d));
    }
    public async Task<WorkflowResult<object>> Publish(ReviewActor a,DateOnly month,PublishSchedule input,string token,CancellationToken ct)
    {
        if(!Manager(a)) return Forbidden();
        if(!ValidMonth(month) || !Reason(input.Reason)) return Fail(400,"invalid_input","Cần tháng và lý do công bố.");
        var officers=await directory.Officers(token,ct);
        await using var tx=await db.Database.BeginTransactionAsync(ct);await CalendarLocks.Read(db,ct);await StaffingLocks.Ward(db,a.WardCode!,ct);
        var d=await db.ScheduleRevisions.SingleOrDefaultAsync(x=>x.Month==month && x.WardCode==a.WardCode && x.Id==input.RevisionId,ct);
        if(d==null) return Fail(404,"not_found","Không tìm thấy bản lịch.");
        if(d.Status=="PUBLISHED" && d.Version==input.ExpectedVersion+1 && d.ActorId==a.Id && d.Reason==input.Reason.Trim()) return Ok(Revision(d));
        if(d.Status!="DRAFT" || d.Version!=input.ExpectedVersion) return Conflict();
        var rows=await Official(a.WardCode!,month).ToArrayAsync(ct);
        var current=rows.Select(Slot).ToArray();
        if(Fingerprint(current)!=d.BaseFingerprint) return Conflict();
        var slots=Slots(d);
        var errors=await Conflicts(a.WardCode!,month,slots,current,ct);
        if(errors.Count!=0) return WorkflowResult<object>.Fail(409,"schedule.conflicts","Lịch đã phát sinh xung đột.",errors.ToArray());
        var closures=await db.CalendarClosures.AsNoTracking().Where(x=>x.CancelledAtUtc==null && (x.WardCode==a.WardCode || x.WardCode==null) &&
            x.ClosureDate>=month && x.ClosureDate<=month.AddMonths(1)).Select(x=>x.ClosureDate).ToArrayAsync(ct);
        var newIds=slots.Select(x=>x.ShiftId).Except(current.Select(x=>x.ShiftId)).ToArray();
        if(await db.Shifts.AnyAsync(x=>newIds.Contains(x.Id),ct)) return Conflict();
        var published = new List<OfficerShift>();
        foreach(var s in slots)
        {
            var row=rows.SingleOrDefault(x=>x.Id==s.ShiftId);
            if(row!=null && Same(s,row)) { published.Add(row); continue; }
            if(!officers.Any(x=>x.Id==s.OfficerId && Eligible(x,a.WardCode!))) return Fail(422,"officer_ineligible","Cán bộ không đủ điều kiện.");
            if(!input.AllowClosure && ClosureHit(s.StartsAt.UtcDateTime,s.EndsAt.UtcDateTime,closures)) return Fail(409,"closure","Cần xác nhận ngoại lệ ngày đóng cửa.");
            if(row==null){row=new OfficerShift {Id=s.ShiftId,WardCode=a.WardCode!,CreatedBy=a.Id,CreatedAtUtc=Now};db.Shifts.Add(row);}
            else if(row.Version!=s.ShiftVersion) return Conflict();
            row.OfficerId=s.OfficerId;row.StartsAtUtc=s.StartsAt.UtcDateTime;row.EndsAtUtc=s.EndsAt.UtcDateTime;row.Version++;
            published.Add(row);
        }
        foreach(var row in rows.Where(x=>slots.All(s=>s.ShiftId!=x.Id)))
        {row.CancelledAtUtc=Now;row.CancelledBy=a.Id;row.CancellationReason=input.Reason.Trim();row.Version++;}
        d.Status="PUBLISHED";d.Version++;d.ActorId=a.Id;d.PublishedAtUtc=Now;d.Reason=input.Reason.Trim();
        d.SlotsJson=JsonSerializer.Serialize(published.Select(Slot));
        foreach(var officerId in current.Except(slots).Concat(slots.Except(current)).Select(s=>s.OfficerId).Distinct())
            WorkflowOutboxCapture.Staffing(db,a.WardCode!,d.Id,officerId,"SCHEDULE_PUBLISHED",false,d.PublishedAtUtc.Value);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Ok(Revision(d));
    }
    public async Task<WorkflowResult<object>> History(ReviewActor a,DateOnly month,CancellationToken ct)
    {
        if(!Manager(a)) return Forbidden();
        if(!ValidMonth(month)) return Fail(400,"month","Dùng ngày đầu tháng.");
        var rows=await db.ScheduleRevisions.AsNoTracking().Where(x=>x.WardCode==a.WardCode && x.Month==month && (x.Status=="PUBLISHED" || x.Status=="BASELINE"))
            .OrderByDescending(x=>x.PublishedAtUtc).ToArrayAsync(ct);
        return Ok(rows.Select(Revision).ToArray());
    }
    public async Task<WorkflowResult<object>> Confirm(ReviewActor a,DateOnly month,ScheduleConfirmation input,CancellationToken ct)
    {
        if(!Officer(a)) return Forbidden();
        if(!ValidMonth(month)) return Fail(400,"month","Dùng ngày đầu tháng.");
        await using var tx=await db.Database.BeginTransactionAsync(ct);await StaffingLocks.Ward(db,a.WardCode!,ct);
        var slots=(await Official(a.WardCode!,month).Where(x=>x.OfficerId==a.Id).ToArrayAsync(ct)).Select(Slot).ToArray();
        var hash=Fingerprint(slots);
        if(slots.Length==0 || hash!=input.Fingerprint) return Conflict();
        var receipt=await db.ScheduleReceipts.SingleOrDefaultAsync(x=>x.WardCode==a.WardCode && x.OfficerId==a.Id && x.Month==month && x.Fingerprint==hash,ct);
        if(receipt==null){receipt=new OfficerScheduleReceipt {WardCode=a.WardCode!,OfficerId=a.Id,Month=month,Fingerprint=hash,ConfirmedAtUtc=Now};db.ScheduleReceipts.Add(receipt);await db.SaveChangesAsync(ct);}
        await tx.CommitAsync(ct);return Ok(receipt);
    }
    public async Task<WorkflowResult<object>> Changes(ReviewActor a,int page,int pageSize,CancellationToken ct,string? status=null)
    {
        if(!Manager(a) && !Officer(a)) return Forbidden();
        if(page is <1 or >100000 || pageSize is <1 or >100) return Fail(400,"page","Phân trang không hợp lệ.");
        if(status is not null && status is not ("PENDING" or "APPROVED" or "REJECTED" or "CANCELLED"))
            return Fail(400,"invalid_status","Trạng thái hợp lệ: PENDING, APPROVED, REJECTED, CANCELLED.");
        var q=db.ShiftChanges.AsNoTracking().Where(x=>x.WardCode==a.WardCode && (a.IsManager || x.OfficerId==a.Id) && (status==null || x.Status==status));
        return Ok(new ChangePage(await q.OrderByDescending(x=>x.CreatedAtUtc ?? x.OriginalStart).ThenBy(x=>x.OriginalStart).ThenBy(x=>x.Id).Skip((page-1)*pageSize).Take(pageSize).ToArrayAsync(ct),page,pageSize,await q.CountAsync(ct)));
    }
    public async Task<WorkflowResult<object>> RequestChange(ReviewActor a,ChangeShiftInput input,CancellationToken ct)
    {
        if(!Officer(a)) return Forbidden();
        if(input.ShiftId==Guid.Empty || !Reason(input.Reason)) return Fail(400,"invalid_input","Kiểm tra mã ca làm và lý do xin nghỉ.");
        await using var tx=await db.Database.BeginTransactionAsync(ct);await StaffingLocks.Ward(db,a.WardCode!,ct);
        var shift=await db.Shifts.SingleOrDefaultAsync(x=>x.Id==input.ShiftId && x.WardCode==a.WardCode && x.OfficerId==a.Id,ct);
        if(shift==null) return Fail(404,"not_found","Không tìm thấy ca của bạn.");
        if(shift.CancelledAtUtc.HasValue || shift.Version!=input.ExpectedVersion || shift.StartsAtUtc<=Now ||
            await db.ShiftChanges.AnyAsync(x=>x.ShiftId==shift.Id && x.Status=="PENDING",ct) ||
            await db.Leaves.AnyAsync(x=>x.WardCode==a.WardCode && x.OfficerId==a.Id && (x.Status=="PENDING" || x.Status=="APPROVED") &&
                x.StartsAtUtc<shift.EndsAtUtc && x.EndsAtUtc>shift.StartsAtUtc,ct)) return Conflict();
        var quotaError=await LeaveQuotaService.ValidateAgainstQuotaAsync(db,a.WardCode!,a.Id,shift.StartsAtUtc,shift.EndsAtUtc,includePending:true,ct:ct);
        if(quotaError is not null) return Fail(400,quotaError.Code,quotaError.Message);
        var row=new ShiftChangeRequest {ShiftId=shift.Id,OfficerId=a.Id,WardCode=a.WardCode!,OriginalVersion=shift.Version,OriginalStart=shift.StartsAtUtc,
            OriginalEnd=shift.EndsAtUtc,ProposedStart=shift.StartsAtUtc,ProposedEnd=shift.EndsAtUtc,Reason=input.Reason.Trim(),CreatedAtUtc=Now};
        db.ShiftChanges.Add(row);
        WorkflowOutboxCapture.Staffing(db,a.WardCode!,row.Id,a.Id,"SHIFT_CHANGE_REQUESTED",true,Now);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Ok(row);
    }
    public async Task<WorkflowResult<object>> DecideChange(ReviewActor a,Guid id,DecideShift input,string token,CancellationToken ct)
    {
        if(!Manager(a) && !Officer(a)) return Forbidden();
        if(input.Decision is not ("APPROVED" or "REJECTED" or "CANCELLED") || !Reason(input.Reason)) return Fail(400,"invalid_input","Cần quyết định và lý do hợp lệ.");
        if(!a.IsManager && input.Decision!="CANCELLED") return Forbidden();
        var officers=input.Decision=="APPROVED"?await directory.Officers(token,ct):[];
        await using var tx=await db.Database.BeginTransactionAsync(ct);await StaffingLocks.Ward(db,a.WardCode!,ct);
        var change=await db.ShiftChanges.SingleOrDefaultAsync(x=>x.Id==id && x.WardCode==a.WardCode && (a.IsManager || x.OfficerId==a.Id),ct);
        if(change==null) return Fail(404,"not_found","Không tìm thấy yêu cầu.");
        if(!a.IsManager && (change.OfficerId!=a.Id || input.Decision!="CANCELLED")) return Forbidden();
        if(a.IsManager && input.Decision=="CANCELLED") return Fail(400,"invalid_input","Manager sử dụng APPROVED hoặc REJECTED.");
        if(change.Status!="PENDING") return Conflict();
        if(input.Decision=="APPROVED")
        {
            var s=await db.Shifts.SingleAsync(x=>x.Id==change.ShiftId,ct);
            if(s.Version!=change.OriginalVersion || s.OfficerId!=change.OfficerId || s.CancelledAtUtc!=null || s.StartsAtUtc<=Now ||
                s.StartsAtUtc!=change.OriginalStart || s.EndsAtUtc!=change.OriginalEnd) return Conflict();
            if(!officers.Any(o=>o.Id==s.OfficerId && Eligible(o,a.WardCode!))) return Fail(422,"officer_ineligible","Cán bộ không đủ điều kiện.");
            if(await db.Leaves.AnyAsync(x=>x.WardCode==a.WardCode && x.OfficerId==s.OfficerId && (x.Status=="PENDING" || x.Status=="APPROVED") &&
                x.StartsAtUtc<s.EndsAtUtc && x.EndsAtUtc>s.StartsAtUtc,ct)) return Conflict();
            var quotaError=await LeaveQuotaService.ValidateAgainstQuotaAsync(db,a.WardCode!,s.OfficerId,s.StartsAtUtc,s.EndsAtUtc,includePending:false,excludeShiftChangeId:change.Id,ct:ct);
            if(quotaError is not null) return Fail(409,quotaError.Code,quotaError.Message);
            var decisionReason=input.Reason.Trim();
            var cancelText=$"Nghỉ theo ca đã duyệt: {decisionReason}";
            s.CancelledBy=a.Id;s.CancelledAtUtc=Now;s.CancellationReason=cancelText.Length<=2000?cancelText:cancelText[..2000];s.Version++;
            var leave=new OfficerLeave
            {
                OfficerId=change.OfficerId,WardCode=change.WardCode,StartsAtUtc=s.StartsAtUtc,EndsAtUtc=s.EndsAtUtc,
                Reason=change.Reason,Status="APPROVED",Version=1,CreatedAtUtc=change.CreatedAtUtc ?? Now,
                DecidedBy=a.Id,DecidedAtUtc=Now,DecisionReason=decisionReason
            };
            db.Leaves.Add(leave);
            db.LeaveDecisions.Add(new OfficerLeaveDecision
            {
                LeaveId=leave.Id,ActorId=a.Id,Version=1,FromStatus="PENDING",ToStatus="APPROVED",Reason=decisionReason,CreatedAtUtc=Now
            });
            change.LeaveId=leave.Id;
        }
        change.DecidedBy=a.Id;change.DecidedAtUtc=Now;change.DecisionReason=input.Reason.Trim();change.Status=input.Decision;
        WorkflowOutboxCapture.Staffing(db,a.WardCode!,change.Id,change.OfficerId,"SHIFT_CHANGE_DECIDED",!a.IsManager,change.DecidedAtUtc.Value);
        await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return Ok(change);
    }
}
