# Bàn giao FE — Ngừng hoạt động phường 2 bước và Quản lý đóng hồ sơ (WARD-LIFECYCLE-1223, 23/12/2026)

> **Trạng thái:** backend **đã deploy Azure lúc 22:45 ngày 23/12/2026**, FE gọi thử được ngay. Các API cần đăng nhập chưa được thử bằng tài khoản thật.
> Gateway: `https://wardmate-gateway.blacksky-02612cf9.japaneast.azurecontainerapps.io`

## 1. Tóm tắt việc FE cần làm

| # | Ưu tiên | Màn hình | Việc |
|---|---|---|---|
| 1 | **Làm trước** | Mọi chỗ hiện tên phường của hồ sơ, tài khoản | Gọi `GET /api/v1/wards?includeInactive=true` để tra tên |
| 2 | **Làm trước** | Công dân tạo/nộp hồ sơ | Xử lý lỗi 409 khi phường không nhận hồ sơ |
| 3 | Cao | Admin → Quản lý phường | Trạng thái, sửa tên, ngừng nhận, ngừng hoạt động, mở lại |
| 4 | Cao | Quản lý phường → chi tiết hồ sơ | Nút "Đóng hồ sơ" |
| 5 | Cao | Chi tiết hồ sơ (công dân, cán bộ, quản lý) | Hiện ai đóng hồ sơ và lý do |
| 6 | Vừa | Admin → tạo tài khoản / gán phường | Không cho chọn phường đã ngừng hoạt động |

Việc 1 và 2 cần lên FE **trước khi** Admin ngừng nhận hồ sơ ở bất kỳ phường thật nào. Hiện cả 6 phường đều `ACTIVE` nên giao diện cũ chưa bị ảnh hưởng.

## 2. Trạng thái phường

```
ACTIVE ──stop-accepting──► NOT_ACCEPTING ──deactivate──► INACTIVE
   ▲                            │                            │
   └────────reactivate──────────┴────────────────────────────┘
```

| `status` | Chữ gợi ý | Tạo/nộp hồ sơ mới | Hồ sơ đang xử lý | Gán cán bộ |
|---|---|---|---|---|
| `ACTIVE` | Đang hoạt động | Được | Bình thường | Được |
| `NOT_ACCEPTING` | Ngừng nhận hồ sơ mới | Không | Xử lý tiếp bình thường | Được |
| `INACTIVE` | Ngừng hoạt động | Không | Không còn hồ sơ dở dang | Không |

Không đi thẳng từ `ACTIVE` sang `INACTIVE`. Không xóa phường, không đổi mã phường, không tự chuyển hồ sơ sang phường khác.

`WardDto` nay là `{ id, code, name, status, statusChangedAtUtc }` (`statusChangedAtUtc` là UTC; **không có trong JSON** nếu phường chưa từng đổi trạng thái, nên khai báo tùy chọn `statusChangedAtUtc?`).

## 3. Danh sách phường đã đổi hành vi

`GET /api/v1/wards` (công khai):
- Không tham số: **chỉ trả phường `ACTIVE`**. Dùng cho ô chọn phường khi công dân tạo hồ sơ.
- `?includeInactive=true`: trả mọi phường. Dùng khi **tra tên phường** theo mã.

Nếu FE dùng một danh sách cho cả hai việc thì phải tách ra; nếu không, hồ sơ cũ của phường đã ngừng sẽ mất tên phường.

`GET /api/v1/accounts/wards` (trang quản trị): trả mọi phường kèm `status`; lọc tùy chọn `?status=ACTIVE,NOT_ACCEPTING`.

## 4. Admin quản lý phường

Quyền: IT_ADMIN. Đường dẫn gốc: `/api/v1/accounts/wards/{wardId}` (`wardId` là `id`, không phải `code`).

| Thao tác | API | Body | Thành công |
|---|---|---|---|
| Sửa tên | `PUT /{wardId}` | `{ "name": "Phường mới" }` | 200 `WardDto` |
| Bước 1: ngừng nhận | `POST /{wardId}/stop-accepting` | không | 200 `WardDto` |
| Xem trước số còn lại | `GET /{wardId}/deactivation-check` | không | 200, xem dưới |
| Bước 2: ngừng hoạt động | `POST /{wardId}/deactivate` | không | 200 `WardDto` + `documentsReadyCount` |
| Mở lại | `POST /{wardId}/reactivate` | không | 200 `WardDto` |

`deactivation-check` trả:

```json
{ "status": "NOT_ACCEPTING", "activeStaffCount": 2, "openApplicationCount": 5, "documentsReadyCount": 3, "canDeactivate": false }
```

**Nút hiển thị theo trạng thái**
- `ACTIVE`: Sửa tên, Ngừng nhận hồ sơ mới.
- `NOT_ACCEPTING`: Sửa tên, Ngừng hoạt động, Mở lại.
- `INACTIVE`: Sửa tên, Mở lại.

**Luồng "Ngừng hoạt động"**
1. Bấm nút → gọi `deactivation-check`, mở hộp xác nhận.
2. Còn hồ sơ dở dang hoặc cán bộ (`canDeactivate = false`): hiện số lượng, khóa nút xác nhận, hướng dẫn xử lý hoặc đóng hết hồ sơ **trước**, rồi mới chuyển phường, gỡ phường hoặc khóa tài khoản cán bộ.
3. `documentsReadyCount > 0`: chỉ cảnh báo "Còn N hồ sơ đã đủ giấy tờ, chưa tiếp nhận tại quầy", vẫn cho xác nhận.
4. Vẫn phải xử lý `409 ward.not_empty`, vì số liệu có thể đổi sau khi xem trước.

**Lưu ý:** khi sửa tên chỉ gửi `name`; gửi kèm `code` sẽ bị 400.

## 5. Công dân tạo và nộp hồ sơ

Áp dụng cho `POST /api/v1/applications` và `POST /api/v1/applications/{id}/submit`:

| Lỗi | FE hiện |
|---|---|
| `409 ward.not_accepting` | "Phường này đang tạm ngừng nhận hồ sơ mới. Vui lòng chọn phường khác." |
| `409 ward.inactive` | "Phường này đã ngừng hoạt động. Vui lòng chọn phường khác." |
| `503 application.iam_unavailable` | "Chưa kiểm tra được phường, vui lòng thử lại." |

- Bản nháp vẫn giữ nguyên khi gặp các lỗi này.
- Gặp 409 thì tải lại danh sách phường, vì danh sách trên màn hình có thể đã cũ.
- **Nộp lại hồ sơ cần bổ sung (`NEED_REVISION`) không bị chặn.** Đừng tự khóa nút nộp lại theo trạng thái phường.

## 6. Quản lý đóng hồ sơ

`POST /api/v1/manager/applications/{id}/cancel`

```json
{ "reason": "Công dân không bổ sung giấy tờ sau nhiều lần nhắc", "expectedAssignmentVersion": 3 }
```

- Hiện nút khi hồ sơ ở `SUBMITTED`, `UNDER_REVIEW` hoặc `NEED_REVISION`, chỉ với vai trò MANAGER.
- `reason` bắt buộc, 5–500 ký tự sau khi bỏ khoảng trắng hai đầu.
- `expectedAssignmentVersion` tùy chọn; nên gửi `assignmentVersion` đang có để tránh ghi đè thay đổi của người khác.
- Hộp xác nhận cần nêu rõ:
  - **"Lý do này sẽ được gửi cho công dân. Không ghi nội dung nội bộ."**
  - "Hồ sơ đã đóng không mở lại hay nộp lại được."
- Dùng chữ **"Đóng hồ sơ"**, không dùng "Từ chối": đây là kết thúc tiền kiểm, không phải quyết định hành chính.
- Thành công trả 200 `{ application, assignedOfficerId, resubmitCount, currentVersionNumber }`; `application.status` là `CANCELLED`. Tải lại danh sách và chi tiết.

Quản lý đăng nhập từ trước 22:45 ngày 23/12 cần **đăng nhập lại** để có quyền mới; phiên cũ có thể nhận 403.

## 7. Hiện thông tin hồ sơ đã hủy/đóng

`ApplicationDto` có thêm:
- `cancelledBy`: `"CITIZEN"`, `"MANAGER"` hoặc null.
- `cancelReason`: lý do, có thể null.

| `cancelledBy` | Hiện |
|---|---|
| `MANAGER` | "Phường đã đóng hồ sơ: {cancelReason}" |
| `CITIZEN` | "Bạn đã hủy hồ sơ" (phía công dân) / "Công dân đã hủy hồ sơ" |
| null | "Hồ sơ đã hủy" |

Danh sách hồ sơ rút gọn **không có** hai trường này, chỉ chi tiết mới có. Hiện lý do dạng chữ thường, không render HTML.

Công dân cũng nhận thông báo "Hồ sơ đã bị phường đóng", nội dung có kèm lý do.

## 8. Bảng lỗi

Lỗi là ProblemDetails; dựa vào `code`, không dựa vào `title`.

| HTTP | `code` | Khi nào | FE xử lý |
|---|---|---|---|
| 400 | `ward.invalid_name` | Tên trống hoặc quá 255 ký tự | Báo tại ô nhập |
| 400 | `ward.code_immutable` | Gửi kèm `code` | Chỉ gửi `name` |
| 400 | `ward.invalid_status_filter` | `status` lọc sai | Sửa tham số |
| 404 | `ward.not_found` | Không có phường | Tải lại danh sách |
| 409 | `ward.name_taken` | Trùng tên phường khác (không phân biệt hoa thường) | Báo tại ô nhập |
| 409 | `ward.invalid_status` | Sai thứ tự bước | Tải lại phường |
| 409 | `ward.not_empty` | Còn hồ sơ dở dang hoặc cán bộ | Hiện số lượng |
| 409 | `ward.inactive` | Gán/tạo tài khoản vào phường đã ngừng, hoặc tạo/nộp hồ sơ | Chọn phường khác |
| 503 | `ward.workflow_unavailable` | Chưa đếm được hồ sơ; phường chưa bị đổi | Cho thử lại |
| 400 | `invalid_input` | Lý do đóng hồ sơ sai độ dài | Báo tại ô nhập |
| 403 | `forbidden` hoặc không có `code` | Hồ sơ phường khác, hồ sơ của chính mình, hoặc thiếu quyền | Báo không có quyền |
| 404 | `application.not_found` | Không có hồ sơ | Quay lại danh sách |
| 409 | `application.invalid_status` | Hồ sơ không còn đóng được | Tải lại hồ sơ |
| 409 | `application.version_conflict` | Phân công vừa đổi | Tải lại rồi cho thử lại |

`409 ward.not_empty` có số lượng ở cấp ngoài cùng, không nằm trong `extensions`:

```json
{
  "status": 409,
  "title": "Phường còn 5 hồ sơ dở dang và 2 tài khoản đang hoạt động. Hãy xử lý hết hồ sơ rồi chuyển cán bộ trước.",
  "code": "ward.not_empty",
  "activeStaffCount": 2,
  "openApplicationCount": 5,
  "documentsReadyCount": 3,
  "traceId": "..."
}
```

## 9. Kiểm tra

Chỉ thử trên phường thử nghiệm `TEST_C`, không thử trên phường thật.

1. Sửa tên phường; thử trùng tên phường khác → báo lỗi tại ô nhập.
2. Ngừng nhận hồ sơ → phường biến khỏi ô chọn của công dân, hồ sơ cũ vẫn hiện tên phường.
3. Đang mở form với phường đó rồi bấm nộp → báo phường ngừng nhận, bản nháp còn nguyên.
4. Hồ sơ `NEED_REVISION` của phường đó vẫn nộp lại được.
5. Quản lý đóng hồ sơ: lý do "abc" bị chặn; lý do hợp lệ → hồ sơ `CANCELLED`, công dân thấy lý do ở chi tiết và thông báo.
6. Hồ sơ `DOCUMENTS_READY` không có nút đóng.
7. Ngừng hoạt động khi còn hồ sơ/cán bộ → hiện đúng số lượng; dọn xong → thành công.
8. Tạo/gán tài khoản vào phường đã ngừng → không chọn được hoặc báo lỗi rõ.
9. Mở lại phường → công dân chọn được như trước.

Chi tiết API: mục WARD-LIFECYCLE-1223 trong `docs/api-guide.md`.
