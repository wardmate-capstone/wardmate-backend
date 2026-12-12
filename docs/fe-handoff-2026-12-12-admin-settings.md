# Handoff FE — Admin toàn quyền các con số hệ thống (12/12/2026)

- **Mã việc:** SYS-SETTINGS-1212. Quy tắc `SYS-SETTINGS-01` trong `docs/system-constraints.md`.
- **API:** `docs/api-guide.md` mục "Admin toàn quyền các con số hệ thống — 12/12/2026".
- **Trạng thái BE:** source xong, build 0/0, test 399/399. **Chưa deploy.** FE dựng màn hình trước theo hợp đồng dưới đây.
- **Chỉ Web, chỉ vai trò `IT_ADMIN`.** Mobile không làm.

## 1. Màn "Cấu hình hệ thống" (mở rộng màn đang có)

Màn hiện tại chỉ sửa `analytics.lookbackDays`. Nay `GET /api/v1/system/settings` trả **toàn bộ** khóa (khoảng 30), có sẵn nhãn tiếng Việt, đơn vị, khoảng hợp lệ và mô tả. FE **không cần** giữ danh sách khóa riêng.

1. Chia 3 tab theo `group`: `AI` → "AI và hạn mức", `DEADLINE` → "Tiền kiểm và giờ làm", `SYSTEM` → "Tệp, đăng nhập, hệ thống".
2. Mỗi dòng: `label`, giá trị hiện tại kèm `unit`, chú thích `description`, khoảng `min`–`max`, mặc định `defaultValue`. `isDefault = true` → nhãn "Mặc định"; ngược lại hiện "Đã sửa bởi … lúc …" (`updatedBy`, `updatedAtUtc`).
3. Nút **Sửa** mở hộp: ô số (chặn ngoài `min`–`max` ngay trên FE), ô **Lý do** bắt buộc (3–500 ký tự). Gửi `PUT /api/v1/system/settings/{key}` với `{ value, expectedVersion: version, reason }`.
4. Nút **Về mặc định** (chỉ khi `isDefault = false`): hỏi lý do, gửi `POST /api/v1/system/settings/{key}/reset` với `{ expectedVersion: version, reason }`.
5. Sau khi lưu: thay dòng bằng phần tử trả về; báo "Đã lưu. Các dịch vụ áp dụng trong khoảng 30 giây."

## 2. Ô nhập thân thiện (khuyến nghị)

Giá trị lưu vẫn là số nguyên; FE chỉ đổi cách hiển thị:

| Khóa | Hiển thị | Quy đổi |
|---|---|---|
| `deadline.workingMinutes` | số giờ làm việc (cho phép lẻ 0,5) | giờ × 60 |
| `deadline.dayStartMinute`, `deadline.dayEndMinute` | ô giờ `HH:mm` | giờ × 60 + phút (16:30 → 990) |
| `deadline.workingDaysMask` | 7 ô chọn Thứ Hai…Chủ nhật | T2=1, T3=2, T4=4, T5=8, T6=16, T7=32, CN=64; cộng lại; phải chọn ít nhất 1 |
| `deadline.pauseOnRevision` | công tắc Có/Không | 1/0 |
| `ai.reviewTemperaturePercent` | số thập phân 0–2, ô "Dùng mặc định Gemini" | × 100; chọn mặc định Gemini → -1 |
| `ai.ragMinScorePercent` | phần trăm | giữ nguyên |

Giờ bắt đầu phải nhỏ hơn giờ kết thúc; FE nên kiểm trước, BE cũng kiểm.

## 3. Cảnh báo cần hiện trên màn

- Tab "Tiền kiểm và giờ làm": "Giá trị mới chỉ áp dụng cho hồ sơ gửi tiền kiểm sau lúc lưu. Hồ sơ đang xử lý giữ hạn cũ."
- `auth.accessTokenMinutes`, `auth.refreshTokenDays`: "Chỉ áp dụng cho lần đăng nhập/làm mới phiên sau lúc lưu."
- Nhóm dung lượng tệp: "Tối đa 20 MB."
- `ai.dailyRequestsTotal`, `ai.maxOutputTokens`: "Tăng có thể vượt hạn mức miễn phí của Gemini."

## 4. Lỗi

| Mã | Hiển thị |
|---|---|
| 400 `system.invalid_setting` | Hiện `detail` của BE (đã nói rõ khoảng hợp lệ). |
| 409 `system.setting_conflict` | "Cấu hình vừa được người khác sửa." Tải lại dòng đó, giữ hộp sửa mở. |
| 404 `system.setting_not_found` | "Khóa cấu hình không còn được hỗ trợ." Tải lại danh sách. |
| 503 `system.administration_disabled` | "Quản trị hệ thống chưa bật trên máy chủ." |
| 403 | Ẩn menu với vai trò khác `IT_ADMIN`. |

## 5. Các màn khác bị ảnh hưởng

- Ô tải giấy tờ, DOCX, ảnh đại diện, tệp đơn nghỉ, PDF kiến thức: **không viết cứng** "tối đa 20 MB / 10 MB". Dùng `detail` của lỗi 413/400 từ BE. Đơn nghỉ đã có `maxDocxBytes` trong `GET .../leave-drafts/settings`.
- Thông báo hết lượt AI (429): dùng `title` của BE, không viết cứng "3 lượt/ngày".
- Nhật ký (`/api/v1/system/audit-logs`): có thêm `action = system.setting.reset`. Hiển thị "Khôi phục mặc định".

## 6. Kiểm thử sau khi BE deploy

1. Đăng nhập IT_ADMIN → thấy 3 tab, khoảng 30 dòng, tất cả "Mặc định".
2. Sửa "Lượt AI rà soát hồ sơ của người dân" từ 3 lên 5 → khoảng 30 giây sau, tài khoản người dân bấm được lượt thứ 4.
3. Sửa "Thời hạn tiền kiểm" lên 54 giờ (3240) → gửi tiền kiểm một hồ sơ mới: hạn xa hơn hồ sơ gửi trước đó. Hồ sơ cũ không đổi hạn.
4. Nhập giờ bắt đầu 17:00 khi giờ kết thúc 16:30 → 400, có thông báo rõ.
5. Hai tab cùng sửa một khóa → tab sau nhận 409.
6. "Về mặc định" → dòng trở lại "Mặc định"; nhật ký có dòng khôi phục.
7. Vai trò khác IT_ADMIN gọi API → 403.
