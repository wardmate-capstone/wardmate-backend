# FE handoff — Giờ làm 8 giờ/ngày, 48 giờ/tuần và chỉ nhận hồ sơ trong ca (16/12/2026)

Mã task backend: `WORK-HOURS-CLAIM-1216`. Dịch vụ: ApplicationWorkflow. Không đổi request/response khi thành công, không có migration.
Chi tiết API: `docs/api-guide.md`, mục "Giờ làm 8 giờ/ngày, 48 giờ/tuần và chỉ nhận hồ sơ trong ca — 16/12/2026". Ràng buộc: `docs/system-constraints.md` WF-WS-09, WF-WS-13.

## 1. Thay đổi nghiệp vụ

| # | Trước | Từ 16/12/2026 |
|---|---|---|
| 1 | Mỗi ngày có ca phải **đủ ít nhất** 8 giờ → không tạo được một ca 4 giờ riêng lẻ | Mỗi ngày **không quá** 8 giờ; tuần Thứ Hai–Chủ Nhật vẫn không quá 48 giờ; tối đa 2 ca/ngày như cũ |
| 2 | Cán bộ bấm "Nhận hồ sơ" lúc nào cũng được | Chỉ nhận hồ sơ mới khi **đang trong ca** và không đang nghỉ đã duyệt |
| 3 | Manager giao/chuyển hồ sơ cho bất kỳ cán bộ hợp lệ | Cán bộ đích phải **đang trong ca** |

Hồ sơ **đã nhận** vẫn xử lý bình thường ngoài ca, ngày nghỉ, ngày lễ: nhận xét, yêu cầu bổ sung, xác nhận đủ giấy tờ, tiếp nhận tại quầy, trả lại — không kiểm tra ca.

## 2. FE cần sửa (bắt buộc)

### 2.1. Đổi mã lỗi giờ làm theo ngày
Mã cũ **không còn được trả về**. Tìm và thay mọi chỗ FE đang so sánh/hiển thị:

| Mã cũ (bỏ) | Mã mới |
|---|---|
| `staffing.daily_hours_insufficient` | `staffing.daily_hours_exceeded` |
| `schedule.daily_hours_insufficient` | `schedule.daily_hours_exceeded` |
| `DAILY_HOURS_INSUFFICIENT:{officerId}:{yyyy-MM-dd}` (trong `details` của `409 schedule.conflicts`) | `DAILY_HOURS_EXCEEDED:{officerId}:{yyyy-MM-dd}` |

Gợi ý thông báo: "Tổng giờ làm trong ngày vượt quá 8 giờ".

### 2.2. Bỏ kiểm tra phía client "tổng ca >= 8 giờ"
Nếu form tạo ca, mẫu tuần hoặc "Xếp lịch hàng loạt" (`POST /api/v1/staffing/schedules/bulk-assign`) đang chặn khi 2 khung ca cộng lại < 8 giờ, đổi thành chặn khi **> 8 giờ**. Ca 4 giờ đơn lẻ nay hợp lệ. Sửa cả chữ hướng dẫn trên giao diện nếu đang ghi "tối thiểu 8 giờ".

### 2.3. Mã lỗi mới khi nhận / giao hồ sơ

| API | Lỗi mới | FE xử lý |
|---|---|---|
| `POST /api/v1/officer/applications/{id}/assign` (cán bộ bấm "Nhận hồ sơ") | `409 application.no_active_shift` | Hiện "Chỉ nhận hồ sơ mới trong ca làm việc". **Không** tự thử lại. Hồ sơ vẫn ở `SUBMITTED`. Không nhầm với 409 "hồ sơ đã được người khác nhận" (mã khác) — với 409 đó vẫn tải lại danh sách như cũ |
| `PUT /api/v1/manager/applications/{id}/assignee` (Manager giao/chuyển) | `422 workflow.officer_unavailable` | Hiện "Cán bộ này hiện không trong ca làm việc, chọn cán bộ khác". Nên lấy danh sách chọn từ `assignment-candidates` (đã lọc theo ca) |

Gợi ý (không bắt buộc): ẩn/làm mờ nút "Nhận hồ sơ" khi cán bộ không có ca đang diễn ra, nhưng vẫn phải xử lý 409 vì backend là nơi quyết định.

## 3. Bảng nghiệm thu (tài khoản thật trên môi trường deploy)

| # | Thao tác | Kết quả mong đợi |
|---|---|---|
| 1 | Cán bộ **không** có ca đang diễn ra bấm "Nhận hồ sơ" | 409 `application.no_active_shift`; hồ sơ vẫn `SUBMITTED` |
| 2 | Cán bộ đang trong ca bấm "Nhận hồ sơ" | 200; hồ sơ `UNDER_REVIEW` |
| 3 | Hồ sơ đã nhận ở bước 2, ngoài ca: nhận xét / xác nhận đủ giấy tờ | 200 |
| 4 | Manager giao hồ sơ cho cán bộ ngoài ca | 422 `workflow.officer_unavailable` |
| 5 | Manager tạo ca 8 giờ 30 phút cho một cán bộ trong một ngày | 400 `staffing.daily_hours_exceeded` |
| 6 | Manager tạo một ca 4 giờ đơn lẻ | 200 |
| 7 | Sửa bản nháp lịch tháng làm một ngày vượt 8 giờ | 409 `schedule.conflicts`, `details` có `DAILY_HOURS_EXCEEDED:...` |

Sau khi test: hủy các ca thử đã tạo ở bước 5–7 để không ảnh hưởng lịch thật.

## 4. Lưu ý
- Lịch đã lưu trước đây không bị sửa; ngày cũ dài hơn 8 giờ chỉ báo lỗi khi Manager sửa đúng ngày đó.
- Nếu môi trường bật chế độ thử `Staffing__SkipShiftCheck=true`, kiểm tra ca bị bỏ qua (chỉ còn chặn nghỉ đã duyệt) → bước 1 và 4 sẽ trả 200. Backend sẽ báo trạng thái cờ này khi deploy.
- Khi gặp 500 hoặc mã lỗi không có trong tài liệu: gửi API, body, thời điểm và `traceId` (nếu có) cho backend.
