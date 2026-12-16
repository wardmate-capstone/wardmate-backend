using Microsoft.EntityFrameworkCore;
using WardMate.Services.ApplicationWorkflow.Application;
using WardMate.Services.ApplicationWorkflow.Domain;

namespace WardMate.Services.ApplicationWorkflow.Infrastructure;

public sealed record QuotaViolation(string Code, string Message);

public sealed class LeaveQuotaService(WorkflowDbContext db, IDispatchDirectory directory, TimeProvider clock) : ILeaveQuotaService
{
    private static WorkflowResult<T> Fail<T>(int status, string code, string message) =>
        WorkflowResult<T>.Fail(status, "staffing." + code, message);

    private static bool ValidYear(int year) => year is >= 2000 and <= 2100;

    private static bool ValidHalfStep(double value, double max) =>
        !double.IsNaN(value) && !double.IsInfinity(value) && value >= 0 && value <= max
        && Math.Abs(value * 2 - Math.Round(value * 2)) < 1e-6;

    private static string? ActorName(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();

    public async Task<WorkflowResult<LeaveQuotaPolicyView?>> GetGlobal(CalendarActor actor, int year, CancellationToken ct)
    {
        if (!actor.CanManageNational) return Fail<LeaveQuotaPolicyView?>(403, "forbidden", "Chỉ IT Admin được xem cấu hình hạn mức ngày nghỉ toàn hệ thống.");
        if (!ValidYear(year)) return Fail<LeaveQuotaPolicyView?>(400, "invalid_period", "Năm phải từ 2000–2100.");
        var row = await db.LeaveAllowancePolicies.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Year == year && x.WardCode == null, ct);
        return WorkflowResult<LeaveQuotaPolicyView?>.Ok(row is null ? null : LeaveQuotaPolicyView.From(row));
    }

    public async Task<WorkflowResult<LeaveQuotaPolicyView>> SetGlobal(CalendarActor actor, GlobalLeaveQuotaInput input, CancellationToken ct)
    {
        if (!actor.CanManageNational) return Fail<LeaveQuotaPolicyView>(403, "forbidden", "Chỉ IT Admin được đặt hạn mức ngày nghỉ toàn hệ thống.");
        if (!ValidYear(input.Year)) return Fail<LeaveQuotaPolicyView>(400, "invalid_period", "Năm phải từ 2000–2100.");
        if (!ValidHalfStep(input.MaxMonthlyDays, 31) || !ValidHalfStep(input.MaxYearlyDays, 366) || input.MaxMonthlyDays > input.MaxYearlyDays)
            return Fail<LeaveQuotaPolicyView>(400, "invalid_quota", "Số ngày nghỉ phải theo bội 0.5, tháng 0–31, năm 0–366 và tháng không lớn hơn năm.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await CalendarLocks.Write(db, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        var row = await db.LeaveAllowancePolicies.SingleOrDefaultAsync(x => x.Year == input.Year && x.WardCode == null, ct);
        if (row is null)
        {
            row = new LeaveAllowancePolicy { Year = input.Year, WardCode = null };
            db.LeaveAllowancePolicies.Add(row);
        }
        row.MaxMonthlyDays = Math.Round(input.MaxMonthlyDays, 1);
        row.MaxYearlyDays = Math.Round(input.MaxYearlyDays, 1);
        row.UpdatedBy = actor.Id;
        row.UpdatedByName = ActorName(actor.FullName);
        row.UpdatedAtUtc = now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return WorkflowResult<LeaveQuotaPolicyView>.Ok(LeaveQuotaPolicyView.From(row));
    }

    public async Task<WorkflowResult<WardLeaveQuotaOverview>> GetWard(ReviewActor actor, int year, int? month, string token, CancellationToken ct)
    {
        if (!actor.IsManager || string.IsNullOrWhiteSpace(actor.WardCode))
            return Fail<WardLeaveQuotaOverview>(403, "forbidden", "Chỉ Manager được xem hạn mức ngày nghỉ của phường.");
        if (!ValidYear(year) || month is < 1 or > 12)
            return Fail<WardLeaveQuotaOverview>(400, "invalid_period", "Năm phải từ 2000–2100, tháng từ 1–12.");

        var targetMonth = month ?? LocalNowDate().Month;
        var wardCode = actor.WardCode!;
        var directoryOfficers = (await directory.Officers(token, ct))
            .Where(x => x.WardCode == wardCode && x.Roles.Contains("FRONT_DESK_OFFICER") && !x.Roles.Contains("MANAGER"))
            .ToArray();

        var policies = await db.LeaveAllowancePolicies.AsNoTracking()
            .Where(x => x.Year == year && (x.WardCode == null || x.WardCode == wardCode))
            .ToArrayAsync(ct);
        var global = policies.SingleOrDefault(x => x.WardCode == null);
        var ward = policies.SingleOrDefault(x => x.WardCode == wardCode);
        var (effMonthly, effYearly) = ResolveLimits(global, ward);

        var (leaves, pendingChanges, shifts) = await LoadYearDataAsync(db, wardCode, null, year, ct);
        var officerIds = directoryOfficers.Select(x => x.Id)
            .Concat(leaves.Select(x => x.OfficerId))
            .Concat(pendingChanges.Select(x => x.OfficerId))
            .Distinct()
            .ToArray();
        var names = directoryOfficers.ToDictionary(x => x.Id, x => (string?)x.FullName);

        var balances = officerIds
            .Select(id =>
            {
                names.TryGetValue(id, out var fullName);
                return BuildBalance(year, targetMonth, wardCode, id, fullName, effMonthly, effYearly,
                    leaves.Where(x => x.OfficerId == id).ToArray(),
                    pendingChanges.Where(x => x.OfficerId == id).ToArray(),
                    shifts.Where(x => x.OfficerId == id).ToArray());
            })
            .OrderBy(x => x.FullName ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(x => x.OfficerId)
            .ToArray();

        return WorkflowResult<WardLeaveQuotaOverview>.Ok(new(
            year,
            targetMonth,
            wardCode,
            global is null ? null : LeaveQuotaPolicyView.From(global),
            ward is null ? null : LeaveQuotaPolicyView.From(ward),
            effMonthly,
            effYearly,
            balances));
    }

    public async Task<WorkflowResult<LeaveQuotaPolicyView>> SetWard(ReviewActor actor, WardLeaveQuotaInput input, CancellationToken ct)
    {
        if (!actor.IsManager || string.IsNullOrWhiteSpace(actor.WardCode))
            return Fail<LeaveQuotaPolicyView>(403, "forbidden", "Chỉ Manager được đặt hạn mức ngày nghỉ cho phường.");
        if (!ValidYear(input.Year)) return Fail<LeaveQuotaPolicyView>(400, "invalid_period", "Năm phải từ 2000–2100.");
        if (!ValidHalfStep(input.MonthlyDays, 31) || !ValidHalfStep(input.YearlyDays, 366) || input.MonthlyDays > input.YearlyDays)
            return Fail<LeaveQuotaPolicyView>(400, "invalid_quota", "Số ngày nghỉ phải theo bội 0.5, tháng 0–31, năm 0–366 và tháng không lớn hơn năm.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await StaffingLocks.Ward(db, actor.WardCode!, ct);
        var global = await db.LeaveAllowancePolicies.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Year == input.Year && x.WardCode == null, ct);
        if (global is null)
            return Fail<LeaveQuotaPolicyView>(409, "global_quota_required", $"IT Admin chưa đặt hạn mức ngày nghỉ tối đa cho năm {input.Year}.");
        if (input.MonthlyDays > global.MaxMonthlyDays)
            return Fail<LeaveQuotaPolicyView>(400, "quota_exceeded_admin_limit", $"Số ngày nghỉ/tháng của phường ({input.MonthlyDays:0.##}) không được vượt mức IT Admin quy định ({global.MaxMonthlyDays:0.##} ngày).");
        if (input.YearlyDays > global.MaxYearlyDays)
            return Fail<LeaveQuotaPolicyView>(400, "quota_exceeded_admin_limit", $"Số ngày nghỉ/năm của phường ({input.YearlyDays:0.##}) không được vượt mức IT Admin quy định ({global.MaxYearlyDays:0.##} ngày).");

        var now = clock.GetUtcNow().UtcDateTime;
        var row = await db.LeaveAllowancePolicies.SingleOrDefaultAsync(x => x.Year == input.Year && x.WardCode == actor.WardCode, ct);
        if (row is null)
        {
            row = new LeaveAllowancePolicy { Year = input.Year, WardCode = actor.WardCode };
            db.LeaveAllowancePolicies.Add(row);
        }
        row.MaxMonthlyDays = Math.Round(input.MonthlyDays, 1);
        row.MaxYearlyDays = Math.Round(input.YearlyDays, 1);
        row.UpdatedBy = actor.Id;
        row.UpdatedByName = ActorName(actor.FullName);
        row.UpdatedAtUtc = now;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return WorkflowResult<LeaveQuotaPolicyView>.Ok(LeaveQuotaPolicyView.From(row));
    }

    public async Task<WorkflowResult<OfficerQuotaBalanceView>> GetMyQuota(ReviewActor actor, int? year, int? month, CancellationToken ct)
    {
        if ((!actor.IsOfficer && !actor.IsManager) || string.IsNullOrWhiteSpace(actor.WardCode))
            return Fail<OfficerQuotaBalanceView>(403, "forbidden", "Không có quyền xem hạn mức ngày nghỉ.");
        var localNow = LocalNowDate();
        var targetYear = year ?? localNow.Year;
        var targetMonth = month ?? localNow.Month;
        if (!ValidYear(targetYear) || targetMonth is < 1 or > 12)
            return Fail<OfficerQuotaBalanceView>(400, "invalid_period", "Năm phải từ 2000–2100, tháng từ 1–12.");

        var wardCode = actor.WardCode!;
        var policies = await db.LeaveAllowancePolicies.AsNoTracking()
            .Where(x => x.Year == targetYear && (x.WardCode == null || x.WardCode == wardCode))
            .ToArrayAsync(ct);
        var (effMonthly, effYearly) = ResolveLimits(
            policies.SingleOrDefault(x => x.WardCode == null),
            policies.SingleOrDefault(x => x.WardCode == wardCode));

        var (leaves, pendingChanges, shifts) = await LoadYearDataAsync(db, wardCode, actor.Id, targetYear, ct);
        return WorkflowResult<OfficerQuotaBalanceView>.Ok(
            BuildBalance(targetYear, targetMonth, wardCode, actor.Id, actor.FullName, effMonthly, effYearly, leaves, pendingChanges, shifts));
    }

    private DateOnly LocalNowDate() => ShiftDurationRules.LocalDay(clock.GetUtcNow().UtcDateTime);

    private static (double? Monthly, double? Yearly) ResolveLimits(LeaveAllowancePolicy? global, LeaveAllowancePolicy? ward)
    {
        if (global is null && ward is null) return (null, null);
        if (global is not null && ward is not null)
            return (Math.Min(ward.MaxMonthlyDays, global.MaxMonthlyDays), Math.Min(ward.MaxYearlyDays, global.MaxYearlyDays));
        var single = global ?? ward!;
        return (single.MaxMonthlyDays, single.MaxYearlyDays);
    }

    private static OfficerQuotaBalanceView BuildBalance(
        int year,
        int month,
        string wardCode,
        Guid officerId,
        string? fullName,
        double? maxMonthly,
        double? maxYearly,
        OfficerLeave[] leaves,
        ShiftChangeRequest[] pendingChanges,
        LeaveStatisticsCalculator.ShiftSlice[] shifts)
    {
        var yearStart = ShiftDurationRules.UtcStartOfLocalDay(new DateOnly(year, 1, 1));
        var yearEnd = ShiftDurationRules.UtcStartOfLocalDay(new DateOnly(year + 1, 1, 1));
        var monthStart = ShiftDurationRules.UtcStartOfLocalDay(new DateOnly(year, month, 1));
        var monthEnd = ShiftDurationRules.UtcStartOfLocalDay(new DateOnly(year, month, 1).AddMonths(1));

        var approvedSlices = leaves.Where(x => x.Status == "APPROVED")
            .Select(x => new LeaveStatisticsCalculator.LeaveSlice(x.OfficerId, x.StartsAtUtc, x.EndsAtUtc))
            .ToArray();
        var pendingSlices = leaves.Where(x => x.Status == "PENDING")
            .Select(x => new LeaveStatisticsCalculator.LeaveSlice(x.OfficerId, x.StartsAtUtc, x.EndsAtUtc))
            .Concat(pendingChanges.Select(x => new LeaveStatisticsCalculator.LeaveSlice(x.OfficerId, x.OriginalStart, x.OriginalEnd)))
            .ToArray();
        var combinedSlices = approvedSlices.Concat(pendingSlices).ToArray();

        var mApproved = LeaveStatisticsCalculator.ComputeLeaveDays(monthStart, monthEnd, approvedSlices, shifts);
        var mCombined = LeaveStatisticsCalculator.ComputeLeaveDays(monthStart, monthEnd, combinedSlices, shifts);
        var mPending = Math.Round(Math.Max(0, mCombined - mApproved), 2, MidpointRounding.AwayFromZero);

        var yApproved = LeaveStatisticsCalculator.ComputeLeaveDays(yearStart, yearEnd, approvedSlices, shifts);
        var yCombined = LeaveStatisticsCalculator.ComputeLeaveDays(yearStart, yearEnd, combinedSlices, shifts);
        var yPending = Math.Round(Math.Max(0, yCombined - yApproved), 2, MidpointRounding.AwayFromZero);

        return new OfficerQuotaBalanceView(
            year,
            month,
            wardCode,
            officerId,
            fullName,
            maxMonthly.HasValue || maxYearly.HasValue,
            maxMonthly,
            maxYearly,
            mApproved,
            mPending,
            maxMonthly.HasValue ? Math.Round(Math.Max(0, maxMonthly.Value - mCombined), 2, MidpointRounding.AwayFromZero) : null,
            yApproved,
            yPending,
            maxYearly.HasValue ? Math.Round(Math.Max(0, maxYearly.Value - yCombined), 2, MidpointRounding.AwayFromZero) : null);
    }

    private static async Task<(OfficerLeave[] Leaves, ShiftChangeRequest[] PendingChanges, LeaveStatisticsCalculator.ShiftSlice[] Shifts)> LoadYearDataAsync(
        WorkflowDbContext db,
        string wardCode,
        Guid? officerId,
        int year,
        CancellationToken ct)
    {
        var yearStartUtc = ShiftDurationRules.UtcStartOfLocalDay(new DateOnly(year, 1, 1));
        var yearEndUtc = ShiftDurationRules.UtcStartOfLocalDay(new DateOnly(year + 1, 1, 1));

        var leaves = await db.Leaves.AsNoTracking()
            .Where(x => x.WardCode == wardCode
                && (!officerId.HasValue || x.OfficerId == officerId.Value)
                && (x.Status == "APPROVED" || x.Status == "PENDING")
                && x.StartsAtUtc < yearEndUtc && x.EndsAtUtc > yearStartUtc)
            .ToArrayAsync(ct);

        var pendingChanges = await db.ShiftChanges.AsNoTracking()
            .Where(x => x.WardCode == wardCode
                && (!officerId.HasValue || x.OfficerId == officerId.Value)
                && x.Status == "PENDING"
                && x.OriginalStart < yearEndUtc && x.OriginalEnd > yearStartUtc)
            .ToArrayAsync(ct);

        var approvedLeaveIds = leaves.Where(x => x.Status == "APPROVED").Select(x => x.Id).ToHashSet();
        var approvedLeaveShiftIds = approvedLeaveIds.Count == 0
            ? new HashSet<Guid>()
            : (await db.ShiftChanges.AsNoTracking()
                .Where(x => x.WardCode == wardCode && x.Status == "APPROVED" && x.LeaveId != null && approvedLeaveIds.Contains(x.LeaveId.Value))
                .Select(x => x.ShiftId)
                .ToArrayAsync(ct)).ToHashSet();

        var shifts = await db.Shifts.AsNoTracking()
            .Where(x => x.WardCode == wardCode
                && (!officerId.HasValue || x.OfficerId == officerId.Value)
                && (x.CancelledAtUtc == null || approvedLeaveShiftIds.Contains(x.Id) || (x.CancelledByLeaveId != null && approvedLeaveIds.Contains(x.CancelledByLeaveId.Value)))
                && x.StartsAtUtc < yearEndUtc && x.EndsAtUtc > yearStartUtc)
            .Select(x => new LeaveStatisticsCalculator.ShiftSlice(x.OfficerId, x.StartsAtUtc, x.EndsAtUtc))
            .ToArrayAsync(ct);

        return (leaves, pendingChanges, shifts);
    }

    public static async Task<QuotaViolation?> ValidateAgainstQuotaAsync(
        WorkflowDbContext db,
        string wardCode,
        Guid officerId,
        DateTime candidateStartUtc,
        DateTime candidateEndUtc,
        bool includePending,
        Guid? excludeLeaveId = null,
        Guid? excludeShiftChangeId = null,
        CancellationToken ct = default)
    {
        if (candidateEndUtc <= candidateStartUtc) return null;
        var firstDay = ShiftDurationRules.LocalDay(candidateStartUtc);
        var lastDay = ShiftDurationRules.InclusiveEndLocalDay(candidateStartUtc, candidateEndUtc);
        var affectedYears = Enumerable.Range(firstDay.Year, lastDay.Year - firstDay.Year + 1).ToArray();

        var policies = await db.LeaveAllowancePolicies.AsNoTracking()
            .Where(x => affectedYears.Contains(x.Year) && (x.WardCode == null || x.WardCode == wardCode))
            .ToArrayAsync(ct);
        if (policies.Length == 0) return null;

        var touchedMonths = new HashSet<(int Year, int Month)>();
        for (var d = firstDay; d <= lastDay; d = d.AddDays(1))
            touchedMonths.Add((d.Year, d.Month));

        foreach (var year in affectedYears)
        {
            var (maxMonthly, maxYearly) = ResolveLimits(
                policies.SingleOrDefault(x => x.WardCode == null && x.Year == year),
                policies.SingleOrDefault(x => x.WardCode == wardCode && x.Year == year));
            if (!maxMonthly.HasValue && !maxYearly.HasValue) continue;

            var (leaves, pendingChanges, shifts) = await LoadYearDataAsync(db, wardCode, officerId, year, ct);
            var slices = leaves
                .Where(x => x.Id != excludeLeaveId && (x.Status == "APPROVED" || (includePending && x.Status == "PENDING")))
                .Select(x => new LeaveStatisticsCalculator.LeaveSlice(x.OfficerId, x.StartsAtUtc, x.EndsAtUtc))
                .Concat(includePending
                    ? pendingChanges.Where(x => x.Id != excludeShiftChangeId)
                        .Select(x => new LeaveStatisticsCalculator.LeaveSlice(x.OfficerId, x.OriginalStart, x.OriginalEnd))
                    : [])
                .Append(new LeaveStatisticsCalculator.LeaveSlice(officerId, candidateStartUtc, candidateEndUtc))
                .ToArray();

            if (maxYearly.HasValue)
            {
                var yStart = ShiftDurationRules.UtcStartOfLocalDay(new DateOnly(year, 1, 1));
                var yEnd = ShiftDurationRules.UtcStartOfLocalDay(new DateOnly(year + 1, 1, 1));
                var projectedYear = LeaveStatisticsCalculator.ComputeLeaveDays(yStart, yEnd, slices, shifts);
                if (projectedYear > maxYearly.Value)
                    return new QuotaViolation("quota_exceeded", $"Tổng số ngày nghỉ năm {year} ({projectedYear:0.##} ngày) vượt hạn mức tối đa ({maxYearly.Value:0.##} ngày/năm).");
            }

            if (maxMonthly.HasValue)
            {
                foreach (var (_, m) in touchedMonths.Where(tm => tm.Year == year).OrderBy(tm => tm.Month))
                {
                    var mStart = ShiftDurationRules.UtcStartOfLocalDay(new DateOnly(year, m, 1));
                    var mEnd = ShiftDurationRules.UtcStartOfLocalDay(new DateOnly(year, m, 1).AddMonths(1));
                    var projectedMonth = LeaveStatisticsCalculator.ComputeLeaveDays(mStart, mEnd, slices, shifts);
                    if (projectedMonth > maxMonthly.Value)
                        return new QuotaViolation("quota_exceeded", $"Tổng số ngày nghỉ tháng {m:00}/{year} ({projectedMonth:0.##} ngày) vượt hạn mức tối đa ({maxMonthly.Value:0.##} ngày/tháng).");
                }
            }
        }

        return null;
    }
}
