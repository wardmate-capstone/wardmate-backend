# FE handoff — Sửa lỗi 500 khi lưu Cấu hình hệ thống (SYS-SETTINGS-FIX-1216) — 16/12/2026

Màn **Cấu hình hệ thống** (IT_ADMIN). Tài liệu gốc của màn này: `docs/fe-handoff-2026-12-12-admin-settings.md`.

## 1. Đã sửa gì

- **Lỗi FE báo ngày 15/12:**
  - `PUT /api/v1/system/settings/{key}` trả **500** với nhiều giá trị hợp lệ, ví dụ `deadline.workingMinutes = 3240`, `deadline.dayStartMinute = 480`, `deadline.pauseOnRevision = 0`, `ai.reviewTemperaturePercent = -1`.
  - Các giá trị nhỏ như 5 hoặc 63 vẫn lưu được.
- **Nguyên nhân:** ở backend, không phải FE. Database còn giới hạn cũ: chỉ cho lưu giá trị từ 1 đến 366.
- **Đã sửa trên Azure ngày 16/12/2026:** database nay nhận mọi giá trị từ -1 đến 1000000. Khoảng đúng của từng khóa vẫn do API kiểm và trả **400**.
- **FE không cần sửa code.** Request, response và mã lỗi giữ nguyên như hand-off 12/12.

## 2. Hành vi mong đợi sau khi sửa

| Trường hợp | Kết quả |
|---|---|
| Giá trị nằm trong `min`–`max` của khóa | **200**; dòng trả về có `value` mới, `version` tăng, `isDefault = false` (trừ khi bằng mặc định) |
| Giá trị ngoài `min`–`max`, hoặc sai quan hệ giữa hai khóa | **400** `system.invalid_setting`; hiện `detail` của BE |
| Gửi `expectedVersion` cũ (người khác vừa sửa) | **409** `system.setting_conflict` |
| Không đăng nhập | **401** |

Không còn trường hợp nào được phép trả **500**. Nếu vẫn gặp 500, hãy gửi cho backend: tên khóa, giá trị đã gửi, thời điểm gọi (giờ VN), và `traceId` trong ProblemDetails nếu response có.

## 3. Kịch bản nghiệm thu (tài khoản IT_ADMIN)

Mỗi lần sửa phải nhập Lý do (3–500 ký tự). Lấy `version` mới nhất từ `GET /api/v1/system/settings` trước mỗi lần lưu.

| # | Thao tác | Giá trị gửi | Kết quả mong đợi |
|---|---|---|---|
| 1 | Sửa số giờ làm việc tiền kiểm thành 54 giờ | `deadline.workingMinutes = 3240` | 200 |
| 2 | Sửa giờ bắt đầu ngày làm việc thành 08:00 | `deadline.dayStartMinute = 480` | 200 |
| 3 | Sửa giờ bắt đầu thành 17:00 khi giờ kết thúc đang là 16:30 | `deadline.dayStartMinute = 1020` (kết thúc `990`) | 400 `system.invalid_setting` |
| 4 | Tắt "Tạm dừng khi chờ bổ sung" | `deadline.pauseOnRevision = 0` | 200 |
| 5 | Chọn "Dùng mặc định Gemini" cho nhiệt độ AI | `ai.reviewTemperaturePercent = -1` | 200 |
| 6 | Bấm **Về mặc định** cho từng khóa vừa sửa | `POST /api/v1/system/settings/{key}/reset` | 200; `isDefault = true` |

Ghi chú cho bước 6:
- Backend **không** có API đặt lại tất cả trong một lần. "Đặt lại tất cả" nghĩa là bấm **Về mặc định** cho từng khóa có `isDefault = false`.
- Mỗi lần đặt lại cũng cần `expectedVersion` mới nhất và lý do.

## 4. Sau khi kiểm xong — bắt buộc

Cấu hình trên Azure dùng chung cho cả hệ thống. Sửa khi test thì hồ sơ thật cũng bị ảnh hưởng ngay, trong khoảng 30 giây. Ví dụ: hạn tiền kiểm và hạn mức hỏi AI của người dân.

- Đưa **mọi khóa đã sửa khi test** về mặc định bằng nút **Về mặc định**.
- Riêng khóa `ai.dailyCitizenAssistPerUser` đang là **5** từ lần test trước, cần đặt lại về mặc định.
- Kiểm lại bằng `GET /api/v1/system/settings`: các khóa đã test phải có `isDefault = true`.

## 5. Tham chiếu

- API: `docs/api-guide.md`, mục "Sửa 16/12/2026 — Lưu cấu hình hệ thống bị 500".
- Ràng buộc: `docs/system-constraints.md`, mục SYS-SETTINGS-01.
- Triển khai: `PROGRESS.md`, mục DEPLOY-1216 (AnalyticsSystem `settingsfix-20261216-01`).
