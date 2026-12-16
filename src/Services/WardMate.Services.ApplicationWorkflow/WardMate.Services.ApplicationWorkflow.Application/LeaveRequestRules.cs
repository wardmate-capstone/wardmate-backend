namespace WardMate.Services.ApplicationWorkflow.Application;

/// <summary>Quy tắc chung cho mọi đường xin nghỉ của cán bộ (đơn nghỉ thường và nháp Word).</summary>
public static class LeaveRequestRules
{
    /// <summary>Sai số cho độ trễ mạng: thời điểm bắt đầu trễ hơn hiện tại tối đa 1 phút vẫn được nhận.</summary>
    public static readonly TimeSpan StartTolerance = TimeSpan.FromMinutes(1);

    public const string PastStartCode = "start_in_past";
    public const string PastStartMessage = "Thời gian bắt đầu nghỉ không được ở quá khứ; chọn lại thời gian bắt đầu từ bây giờ trở đi.";
    public const string NoShiftCode = "no_scheduled_shift";
    public const string NoShiftMessage = "Khoảng xin nghỉ không có ca làm nào của bạn; chỉ được xin nghỉ khi khoảng nghỉ có ít nhất một ca làm. Ngày lễ, ngày đóng cửa và ngày không có ca trong khoảng nghỉ được bỏ qua, không tính vào số ngày nghỉ.";

    /// <summary>WF-WS-14: không cho xin nghỉ hồi tố.</summary>
    public static bool StartsInPast(DateTime startsAtUtc, DateTime nowUtc) => startsAtUtc < nowUtc - StartTolerance;

    /// <summary>WF-WS-11 (sửa 16/12/2026): chỉ cần khoảng nghỉ giao với ít nhất một ca còn hiệu lực.</summary>
    public static bool HasAnyShift(DateTime startsAtUtc, DateTime endsAtUtc, IEnumerable<ShiftDurationRules.Interval> activeShifts) =>
        endsAtUtc > startsAtUtc && activeShifts.Any(s => s.StartsAtUtc < endsAtUtc && s.EndsAtUtc > startsAtUtc);
}
