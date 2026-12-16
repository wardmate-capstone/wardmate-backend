# FE handoff — Hồ sơ kẹt ở cán bộ không còn xử lý được (16/12/2026)

Mã task backend: `ASSIGN-GAPS-1216`. Dịch vụ: ApplicationWorkflow. Không migration, không cấu hình mới. Gateway đã có route.
Chi tiết API: `docs/api-guide.md`, mục "Hồ sơ kẹt ở cán bộ không còn xử lý được — 16/12/2026". Ràng buộc: `docs/system-constraints.md` WF-ASSIGN-RESUBMIT-01, WF-ASSIGN-STRANDED-01.

## 1. Vấn đề đã sửa

Trước đây hồ sơ đã có cán bộ phụ trách nằm yên khi cán bộ đó bị khóa, chuyển phường, mất vai trò/lĩnh vực hoặc đang nghỉ: người khác không nhận được, Manager không được báo, hạn tiền kiểm vẫn chạy. Nay:

- **Tự động:** công dân nộp lại hồ sơ (`POST /api/v1/applications/{id}/resubmit`) mà cán bộ cũ đang nghỉ đã duyệt → hồ sơ về `SUBMITTED` **không cán bộ** (`assignedOfficerId = null`), Manager và cán bộ một cửa của phường nhận thông báo. Request/response không đổi.
- **Manager xử lý tay:** API mới để xem danh sách hồ sơ kẹt và gỡ hàng loạt về hàng chờ chung.

## 2. API mới

### 2.1. Danh sách hồ sơ kẹt
`GET /api/v1/manager/applications/stranded` — Manager có phường. Không tham số. Trả **mảng** (không phân trang), hạn tiền kiểm gần nhất trước; mảng rỗng khi không có hồ sơ kẹt.

```json
[{ "id": "…", "applicationCode": "HS-20261210-00000114", "procedureTitle": "…", "status": "UNDER_REVIEW",
   "officerId": "…", "officerName": "Nguyễn Văn B", "assignmentVersion": 3, "dueAtUtc": "2026-12-18T09:30:00Z",
   "reasons": ["ACCOUNT_INACTIVE"] }]
```

Dịch mã `reasons` (một hồ sơ có thể có nhiều lý do):

| Mã | Hiển thị gợi ý |
|---|---|
| `NOT_IN_WARD` | Cán bộ đã chuyển khỏi phường |
| `ACCOUNT_INACTIVE` | Tài khoản cán bộ đã bị khóa |
| `WARD_MISMATCH` | Cán bộ không thuộc phường của hồ sơ |
| `ROLE_MISMATCH` | Cán bộ không còn vai trò tiếp nhận |
| `CATEGORY_MISMATCH` | Cán bộ không còn được phân lĩnh vực này |
| `APPROVED_LEAVE` | Cán bộ đang nghỉ đã duyệt |

Cán bộ chỉ đang ngoài ca **không** bị coi là kẹt.

Lỗi: `403 dispatch.forbidden` (không phải Manager có phường); `503 dispatch.dependency_unavailable` (IAM lỗi — hiện "Không kiểm tra được tình trạng cán bộ, thử lại sau").

### 2.2. Gỡ hàng loạt về hàng chờ
`POST /api/v1/manager/applications/stranded/release` — Manager có quyền ghi điều phối.

```json
{ "applicationIds": ["…", "…"], "reason": "Cán bộ B đã nghỉ việc" }
```

- `applicationIds`: 1–50 ID; `reason`: 5–500 ký tự. Sai → `400 dispatch.invalid_input`.
- Kết quả `200`:

```json
{ "released": 2, "items": [
  { "applicationId": "…", "released": true,  "skipped": null,           "status": "SUBMITTED",       "assignmentVersion": 4 },
  { "applicationId": "…", "released": false, "skipped": "USE_TRANSFER", "status": "DOCUMENTS_READY", "assignmentVersion": 3 } ] }
```

Hồ sơ được gỡ: `UNDER_REVIEW` → `SUBMITTED`; `SUBMITTED` và `NEED_REVISION` giữ trạng thái, chỉ bỏ cán bộ. Một hồ sơ bị bỏ qua không làm hỏng cả lô.

Dịch mã `skipped`:

| Mã | Hiển thị gợi ý | FE làm gì |
|---|---|---|
| `NOT_FOUND` | Không tìm thấy hồ sơ | Tải lại danh sách |
| `NOT_ASSIGNED` | Hồ sơ đã không còn cán bộ phụ trách | Tải lại danh sách |
| `USE_TRANSFER` | Hồ sơ đã đủ giấy tờ, cần chuyển cho cán bộ khác | Mở hộp chuyển cán bộ (`POST /api/v1/manager/applications/{id}/assignments`) |
| `INVALID_STATUS` | Hồ sơ đã tiếp nhận hoặc kết thúc | Tải lại danh sách |
| `OFFICER_AVAILABLE` | Cán bộ đã xử lý được trở lại, không gỡ | Tải lại danh sách |

## 3. FE cần làm (màn điều phối của Manager)

1. **Cảnh báo:** gọi `GET …/stranded` khi mở màn điều phối; nếu mảng khác rỗng, hiện thẻ cảnh báo "N hồ sơ đang gắn cán bộ không còn xử lý được".
2. **Bảng hồ sơ kẹt:** cột mã hồ sơ, thủ tục, trạng thái, cán bộ, lý do (dịch mã bảng 2.1), hạn tiền kiểm; ô chọn từng dòng và "chọn tất cả" (tối đa 50).
3. **Nút "Gỡ về hàng chờ":** bật khi có dòng được chọn; mở hộp nhập lý do (bắt buộc, 5–500 ký tự, kiểm phía client) → gọi `POST …/stranded/release`.
4. **Kết quả:** hiện "Đã gỡ X hồ sơ"; liệt kê hồ sơ bị bỏ qua kèm lý do (bảng 2.2). Với `USE_TRANSFER` (`DOCUMENTS_READY`) đưa nút "Chuyển cán bộ" dùng API chuyển có sẵn.
5. Sau khi gỡ: **tải lại** danh sách hồ sơ kẹt và danh sách điều phối.

## 4. Bảng nghiệm thu (tài khoản Manager thật)

| # | Thao tác | Kết quả mong đợi |
|---|---|---|
| 1 | Mở màn điều phối / `GET /api/v1/manager/applications/stranded` | 200, mảng (có thể rỗng) |
| 2 | IT Admin khóa thử một cán bộ test đang giữ hồ sơ, tải lại | Hồ sơ đó xuất hiện, lý do `ACCOUNT_INACTIVE` |
| 3 | Chọn hồ sơ ở bước 2, "Gỡ về hàng chờ", lý do "Test gỡ hồ sơ kẹt" | 200, `released = 1`; hồ sơ về `SUBMITTED`, không cán bộ |
| 4 | Gửi 0 hồ sơ hoặc lý do dưới 5 ký tự | 400 `dispatch.invalid_input` |
| 5 | Cán bộ có nghỉ đã duyệt đang hiệu lực; công dân nộp lại hồ sơ `NEED_REVISION` của cán bộ đó | Hồ sơ `SUBMITTED` không cán bộ; Manager nhận thông báo |
| 6 | Hồ sơ `DOCUMENTS_READY` của cán bộ bị khóa, bấm gỡ | `skipped = USE_TRANSFER`; chuyển cán bộ bằng API chuyển |

**Sau khi test (bắt buộc):** mở khóa cán bộ test; nếu cần, giao lại hồ sơ thử cho cán bộ phù hợp.

## 5. Lưu ý
- Danh sách không phân trang; phường bình thường chỉ có vài hồ sơ kẹt.
- Gửi ID từ danh sách cũ sau khi cán bộ đã được mở khóa sẽ nhận `OFFICER_AVAILABLE` — không có gì thay đổi.
- Khi gặp 500 hoặc mã lỗi không có trong tài liệu: gửi API, body, thời điểm và `traceId` (nếu có) cho backend.
