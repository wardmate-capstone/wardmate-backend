# FE handoff — Lịch làm việc, ca, nghỉ phép và nhận hồ sơ (16/12/2026)

File này gộp hai đợt sửa backend cùng ngày, đều ở dịch vụ ApplicationWorkflow:

| Phần | Mã task | Nội dung | Trạng thái |
|---|---|---|---|
| A | `WORK-HOURS-CLAIM-1216` | Giờ làm 8 giờ/ngày, 48 giờ/tuần; chỉ nhận hồ sơ mới khi đang trong ca | Đã deploy 16/12 |
| B | `SCHEDULE-GAPS-1216` | Ngày lễ hủy/khôi phục ca, duyệt nghỉ hủy ca, không xin nghỉ hồi tố, xin nghỉ qua ngày lễ, bỏ xác nhận lịch | Chờ deploy (backend sẽ báo) |

Chi tiết API: `docs/api-guide.md`, mục "Giờ làm 8 giờ/ngày, 48 giờ/tuần và chỉ nhận hồ sơ trong ca — 16/12/2026" và "Sửa lỗ hổng lịch làm, ca và nghỉ phép — 16/12/2026". Ràng buộc: `docs/system-constraints.md` WF-WS-09, WF-WS-11, WF-WS-13 → WF-WS-17.

---

## Phần A — Giờ làm và nhận hồ sơ trong ca

### A1. Thay đổi nghiệp vụ

| # | Trước | Từ 16/12/2026 |
|---|---|---|
| 1 | Mỗi ngày có ca phải **đủ ít nhất** 8 giờ → không tạo được một ca 4 giờ riêng lẻ | Mỗi ngày **không quá** 8 giờ; tuần Thứ Hai–Chủ Nhật vẫn không quá 48 giờ; tối đa 2 ca/ngày như cũ |
| 2 | Cán bộ bấm "Nhận hồ sơ" lúc nào cũng được | Chỉ nhận hồ sơ mới khi **đang trong ca** và không đang nghỉ đã duyệt |
| 3 | Manager giao/chuyển hồ sơ cho bất kỳ cán bộ hợp lệ | Cán bộ đích phải **đang trong ca** |

Hồ sơ **đã nhận** vẫn xử lý bình thường ngoài ca, ngày nghỉ, ngày lễ: nhận xét, yêu cầu bổ sung, xác nhận đủ giấy tờ, tiếp nhận tại quầy, trả lại — không kiểm tra ca.

### A2. FE cần sửa

**Đổi mã lỗi giờ làm theo ngày** — mã cũ không còn được trả về:

| Mã cũ (bỏ) | Mã mới |
|---|---|
| `staffing.daily_hours_insufficient` | `staffing.daily_hours_exceeded` |
| `schedule.daily_hours_insufficient` | `schedule.daily_hours_exceeded` |
| `DAILY_HOURS_INSUFFICIENT:{officerId}:{yyyy-MM-dd}` (trong `details` của `409 schedule.conflicts`) | `DAILY_HOURS_EXCEEDED:{officerId}:{yyyy-MM-dd}` |

Gợi ý thông báo: "Tổng giờ làm trong ngày vượt quá 8 giờ".

**Bỏ kiểm tra phía client "tổng ca >= 8 giờ"** ở form tạo ca, mẫu tuần, "Xếp lịch hàng loạt" (`POST /api/v1/staffing/schedules/bulk-assign`): đổi thành chặn khi **> 8 giờ**. Ca 4 giờ đơn lẻ nay hợp lệ. Sửa cả chữ hướng dẫn "tối thiểu 8 giờ" nếu có.

**Mã lỗi mới khi nhận / giao hồ sơ:**

| API | Lỗi mới | FE xử lý |
|---|---|---|
| `POST /api/v1/officer/applications/{id}/assign` (cán bộ bấm "Nhận hồ sơ") | `409 application.no_active_shift` | Hiện "Chỉ nhận hồ sơ mới trong ca làm việc". **Không** tự thử lại. Hồ sơ vẫn `SUBMITTED`. Không nhầm với 409 "hồ sơ đã được người khác nhận" (mã khác) — với 409 đó vẫn tải lại danh sách như cũ |
| `PUT /api/v1/manager/applications/{id}/assignee` (Manager giao/chuyển) | `422 workflow.officer_unavailable` | Hiện "Cán bộ này hiện không trong ca làm việc, chọn cán bộ khác". Lấy danh sách chọn từ `assignment-candidates` (đã lọc theo ca) |

Gợi ý (không bắt buộc): làm mờ nút "Nhận hồ sơ" khi cán bộ không có ca đang diễn ra, nhưng vẫn phải xử lý 409.

---

## Phần B — Ngày lễ, ca, nghỉ phép và xác nhận lịch

### B1. Thay đổi nghiệp vụ

| # | Tình huống | Từ 16/12/2026 |
|---|---|---|
| 1 | Khai báo ngày đóng cửa/lễ cho ngày **đã có ca** | Các ca chưa bắt đầu trong ngày đó tự bị hủy (ca đang diễn ra hôm nay được giữ). Hủy ngày đóng cửa → ca được khôi phục (trừ khi cán bộ đã có ca/nghỉ khác trùng giờ) |
| 2 | Manager tạo ca lẻ vào ngày đóng cửa/lễ | Bị chặn, trừ khi xác nhận trực lễ (`allowClosure: true`) |
| 3 | Cán bộ xin nghỉ với giờ bắt đầu ở quá khứ | Bị chặn (sai số 1 phút) |
| 4 | Xin nghỉ nhiều ngày đi qua ngày lễ/cuối tuần (ví dụ Thứ Năm → Thứ Hai) | Được phép nếu khoảng nghỉ có **ít nhất một** ca của mình; ngày không ca ở giữa không tính vào số ngày nghỉ |
| 5 | Manager duyệt nghỉ | Ca nằm **trọn** trong khoảng nghỉ bị hủy; ca chỉ giao một phần được giữ. Thống kê vẫn tính đủ ngày nghỉ. Hủy đơn đã duyệt → ca chưa bắt đầu được khôi phục |
| 6 | Cán bộ xác nhận lịch tháng | **Không cần nữa** — lịch công bố được coi là đã xác nhận |

Ca bị hủy tự động có `cancellationReason` dạng "Ngày đóng cửa/nghỉ lễ dd/MM/yyyy: …" hoặc "Nghỉ đã duyệt: …"; cán bộ nhận thông báo `SHIFT_CHANGED`.

### B2. Thay đổi API

| API | Thay đổi |
|---|---|
| `POST /api/v1/staffing/closures`, `POST /api/v1/staffing/closures/national` | Response thêm `cancelledShifts` (số ca bị hủy) |
| `POST /api/v1/staffing/closures/national/yearly` | Response thêm `cancelledShifts` |
| `POST /api/v1/staffing/closures/{id}/cancel` | Response thêm `restoredShifts` (số ca khôi phục) |
| `POST /api/v1/staffing/shifts` | Body thêm tùy chọn `"allowClosure": true`; thiếu cờ khi rơi vào ngày đóng cửa → `409 staffing.closure` |
| `POST /api/v1/staffing/leaves` | Mới: `400 staffing.start_in_past`. `400 staffing.no_scheduled_shift` nay chỉ khi cả khoảng nghỉ không có ca nào (thông điệp không còn kèm ngày) |
| `POST/PATCH /api/v1/staffing/leave-drafts…`, `…/{id}/submit` | Mới: `400 leave.start_in_past`; `leave.no_scheduled_shift` theo quy tắc mới như trên |
| `POST /api/v1/staffing/leaves/{id}/decision` | Request/response không đổi; sau `APPROVED`/`CANCELLED` lịch thay đổi |
| `GET /api/v1/staffing/schedules/{month}` | Thêm `confirmationRequired: false`; mỗi `confirmations[]` có `confirmedAtUtc` luôn có giá trị và `autoConfirmed: true` nếu cán bộ chưa bấm xác nhận |
| `POST /api/v1/staffing/schedules/{month}/confirm` | Vẫn chạy nhưng không bắt buộc |

### B3. FE cần sửa

1. **Ngày đóng cửa:** sau khi khai báo/hủy ngày đóng cửa, hiện số `cancelledShifts` / `restoredShifts` (ví dụ "Đã hủy 5 ca trong ngày này") và **tải lại lịch**.
2. **Tạo ca vào ngày lễ:** khi nhận `409 staffing.closure`, hỏi Manager "Ngày này là ngày đóng cửa/nghỉ lễ. Vẫn xếp ca trực?" → đồng ý thì gửi lại cùng body kèm `"allowClosure": true`.
3. **Xin nghỉ:** hiện thông báo cho `staffing.start_in_past` / `leave.start_in_past` ("Giờ bắt đầu nghỉ không được ở quá khứ"); nên chặn sẵn trên date picker. Bỏ kiểm tra phía client "mọi ngày phải có ca" nếu FE đang làm.
4. **Duyệt nghỉ:** sau khi duyệt hoặc hủy đơn, **tải lại lịch** vì ca có thể bị hủy/khôi phục.
5. **Xác nhận lịch:** khi `confirmationRequired == false`, **ẩn** nút "Xác nhận lịch", banner/nhắc xác nhận và trạng thái "chưa xác nhận". Có thể hiện "Tự động xác nhận" khi `autoConfirmed == true`.

---

## Bảng nghiệm thu (tài khoản thật trên môi trường deploy)

**Phần A**

| # | Thao tác | Kết quả mong đợi |
|---|---|---|
| A1 | Cán bộ **không** có ca đang diễn ra bấm "Nhận hồ sơ" | 409 `application.no_active_shift`; hồ sơ vẫn `SUBMITTED` |
| A2 | Cán bộ đang trong ca bấm "Nhận hồ sơ" | 200; hồ sơ `UNDER_REVIEW` |
| A3 | Hồ sơ đã nhận ở A2, ngoài ca: nhận xét / xác nhận đủ giấy tờ | 200 |
| A4 | Manager giao hồ sơ cho cán bộ ngoài ca | 422 `workflow.officer_unavailable` |
| A5 | Manager tạo ca 8 giờ 30 phút cho một cán bộ trong một ngày | 400 `staffing.daily_hours_exceeded` |
| A6 | Manager tạo một ca 4 giờ đơn lẻ | 200 |
| A7 | Sửa bản nháp lịch tháng làm một ngày vượt 8 giờ | 409 `schedule.conflicts`, `details` có `DAILY_HOURS_EXCEEDED:...` |

**Phần B** (chỉ chạy sau khi backend báo đã deploy SCHEDULE-GAPS-1216)

| # | Thao tác | Kết quả mong đợi |
|---|---|---|
| B1 | Khai báo ngày đóng cửa phường cho ngày đã có ca (tương lai) | 200, `cancelledShifts` > 0; ca biến khỏi lịch |
| B2 | Hủy ngày đóng cửa ở B1 | 200, `restoredShifts` > 0; ca hiện lại |
| B3 | Tạo ca lẻ vào ngày lễ, không có `allowClosure` | 409 `staffing.closure` |
| B4 | Gửi lại B3 với `allowClosure: true` | 200 |
| B5 | Xin nghỉ với giờ bắt đầu ở quá khứ | 400 `staffing.start_in_past` |
| B6 | Xin nghỉ Thứ Năm → Thứ Hai đi qua ngày lễ/cuối tuần (có ca Thứ Năm hoặc Thứ Hai) | 200 |
| B7 | Manager duyệt một đơn nghỉ cả ngày | Ca ngày đó bị hủy; thống kê nghỉ vẫn tính ngày đó |
| B8 | `GET /api/v1/staffing/schedules/{month}` | `confirmationRequired: false`; không còn nút xác nhận lịch |

**Sau khi test (bắt buộc):** hủy các ca, ngày đóng cửa và đơn nghỉ đã tạo thử để không ảnh hưởng lịch thật.

## Lưu ý

- Lịch đã lưu trước đây không bị sửa; ngày cũ dài hơn 8 giờ chỉ báo lỗi khi Manager sửa đúng ngày đó. Ca đã hủy trước 16/12 vì lý do khác không bị khôi phục.
- Trên Azure hiện `Staffing__SkipShiftCheck=false`, nên kiểm tra ca có hiệu lực (A1, A4 sẽ bị chặn đúng).
- Khi gặp 500 hoặc mã lỗi không có trong tài liệu: gửi API, body, thời điểm và `traceId` (nếu có) cho backend.
