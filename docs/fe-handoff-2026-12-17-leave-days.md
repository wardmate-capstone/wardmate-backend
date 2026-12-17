# FE handoff — Ngày không có ca tính 0 ngày nghỉ (17/12/2026)

Mã task backend: `LEAVE-DAYS-1217`. Dịch vụ: ApplicationWorkflow. **Đã deploy 17/12/2026** (Workflow `leavedays-20261217-01`). Không đổi API, không migration, không cấu hình mới.
Ràng buộc: `docs/system-constraints.md` WF-WS-11 (sửa 17/12). API: `docs/api-guide.md`, mục "Xin nghỉ nhiều ngày qua ngày lễ (WF-WS-11 sửa)".

**FE không phải sửa code.** File này để FE biết backend đã sửa gì và nghiệm thu.

## 1. Vấn đề đã sửa

Từ 16/12, đơn nghỉ nhiều ngày được phép đi qua ngày lễ, cuối tuần hoặc ngày chưa xếp ca, miễn là khoảng nghỉ có ít nhất một ca của cán bộ. Nhưng phần **tính số ngày** vẫn đếm ngày không có ca là 1 ngày. Ví dụ đơn T5→T2 chỉ có ca T5 và T2 bị tính 5 ngày thay vì 2. Hậu quả:

- Gửi/duyệt đơn có thể báo `quota_exceeded` sai.
- Số dư hạn mức và thống kê nghỉ bị thổi phồng.

Nay ngày không có ca trong khoảng nghỉ tính **0 ngày**. Quy tắc còn lại giữ nguyên:

| Trường hợp trong một ngày | Số ngày tính |
|---|---|
| Ngày không có ca (lễ, cuối tuần, chưa xếp ca) | 0 |
| Ngày có 1 ca, nghỉ ca đó | 1 |
| Ngày có 2 ca, nghỉ 1 ca | 0,5 |
| Ngày có 2 ca, nghỉ cả 2 ca | 1 |

Ca bị tự hủy khi đơn nghỉ được duyệt vẫn được tính là có ca, nên đơn đã duyệt **không** thành 0 ngày.

## 2. Chỗ hiển thị bị ảnh hưởng (request/response không đổi)

| API | Trường đổi giá trị |
|---|---|
| `POST /api/v1/staffing/leaves`, nộp nháp Word `POST /api/v1/staffing/leave-drafts/{id}/submit`, duyệt đơn | Ít bị chặn `quota_exceeded` sai hơn |
| `GET /api/v1/staffing/leave-quotas/my` | `monthlyApprovedDays`, `monthlyPendingDays`, `monthlyRemainingDays`, `yearlyApprovedDays`, `yearlyPendingDays`, `yearlyRemainingDays` |
| `GET /api/v1/staffing/leave-quotas/ward` | Các trường như trên trong `officers[]` |
| `GET /api/v1/staffing/leaves/statistics` | `approvedDays` (tổng, theo cán bộ, theo tháng) |

Số ngày được tính lại mỗi lần đọc (không lưu vào DB). Vì vậy **đơn cũ** có ngày không ca sẽ tự giảm số ngày ngay sau deploy. Đây là hành vi đúng theo WF-WS-11, không phải lỗi dữ liệu.

Nếu web đang tự ước tính số ngày ở form xin nghỉ, cách tính phải khớp bảng ở mục 1 (web hiện đã tính ngày không ca = 0, nên không cần đổi).

## 3. Nghiệm thu (tài khoản thật)

Chuẩn bị: một cán bộ có ca T5 và T2 tuần tới, **không** có ca T6, T7, CN (hoặc T6 là ngày lễ).

| # | Thao tác | Kết quả mong đợi |
|---|---|---|
| 1 | Cán bộ xin nghỉ T5→T2 | Số ngày hiển thị (số dư chờ duyệt) là **2**, không phải 5 |
| 2 | Như bước 1, với hạn mức tháng/năm chỉ còn 3 ngày | Gửi đơn thành công, **không** báo `quota_exceeded` |
| 3 | Manager duyệt đơn ở bước 1; mở hạn mức (`leave-quotas/my`, `leave-quotas/ward`) và thống kê (`leaves/statistics`) | Vẫn là **2** ngày đã duyệt |
| 4 | Xin nghỉ cả ngày vào ngày chỉ có 1 ca | **1** ngày |
| 5 | Ngày có 2 ca: xin nghỉ 1 ca, rồi thử nghỉ cả 2 ca | **0,5** ngày / **1** ngày |

Sau khi test: hủy các đơn nghỉ đã tạo thử (và khôi phục ca nếu bị hủy khi duyệt).

## 4. Nếu thấy sai

Ghi lại: mã cán bộ, khoảng ngày nghỉ, danh sách ca của cán bộ trong khoảng đó, giá trị API trả về và giá trị mong đợi. Gửi cho chủ dự án để chuyển backend.
