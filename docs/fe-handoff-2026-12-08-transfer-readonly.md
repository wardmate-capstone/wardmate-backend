# Bàn giao Backend → Frontend: Quyền đọc/ghi hồ sơ sau điều phối (`TRANSFER`) & chống cache

- **Ngày cập nhật:** 08/12/2026 (`13:40 Asia/Saigon`)
- **Nhánh / Commit đã deploy:** `kha` (`5d4499e`)
- **Môi trường đã cập nhật trên Azure:**
  - `wardmate-application-workflow` → tag `workflow-20261208-01` (`sha256:ffa65b96a06d7f0b5ffd12a7abba49d9e54cda258be26235e177060d12c3ca90`), `/api/application-workflow/health/ready` trả `HTTP 200` (`database: reachable`, `rabbitmq: connected`).
  - `wardmate-documentform` → tag `documentform-20261208-01` (`sha256:fa13794101d8a8c89fe3037e26f08859ca802b4d2471181c60908d9555bf3e6b`), `/api/document-form/health/ready` trả `HTTP 200` (`database: reachable`).
  - `wardmate-gateway`: giữ nguyên bản hiện hành (không bật `OutputCache`/`ResponseCaching`, chuyển tiếp nguyên trạng `Cache-Control: no-store` từ downstream).

---

## 1. Tóm tắt các thay đổi Backend đã hoàn tất

### 1.1. Chống cache dữ liệu hồ sơ & quyền thao tác (`Cache-Control: no-store`)
Các endpoint đọc sau đã gắn header `Cache-Control: no-store` để tránh trình duyệt/proxy giữ trạng thái cũ (`assignedOfficerId`, `assignmentVersion`, `canMutate`) sau khi Manager thực hiện `TRANSFER` từ FD1 sang FD2:

- **ApplicationWorkflow:**
  - `GET /api/v1/officer/applications`
  - `GET /api/v1/officer/applications/pending`
  - `GET /api/v1/officer/applications/{id}`
  - `GET /api/v1/applications`
  - `GET /api/v1/applications/{id}` (khi request đã xác thực)
  - `GET /api/v1/applications/{id}/comments`
  - `GET /api/v1/applications/{id}/versions`
  - `GET /api/v1/applications/{id}/diff`
- **DocumentForm:**
  - `GET /api/v1/officer/applications/{applicationId}/submissions`
  - `GET /api/v1/officer/submissions/{id}/docx`

### 1.2. Giữ nguyên quyền đọc cùng phường cho FD1, khóa toàn bộ quyền ghi với `403 ProblemDetails` nhất quán
Khi Manager `TRANSFER` hồ sơ từ FD1 sang FD2 (cùng phường):
- `assignedOfficerId` chuyển sang FD2, `assignmentVersion` tăng lên, và trường `canMutate` trả về cho FD1 là `false` (với FD2 là `true`).
- FD1 **vẫn xem được** chi tiết hồ sơ cùng phường, danh sách bình luận (`comments`), lịch sử phiên bản (`versions`/`diff`), danh sách biểu mẫu (`submissions`) và tải DOCX (ở chế độ chỉ đọc).
- Mọi thao tác ghi từ FD1 đều bị chặn và trả **HTTP `403`** chuẩn `ProblemDetails` (không còn `Forbid()` rỗng ở pre-check `confirm-readiness` hay mã `document.workflow_review_failed` khi Workflow từ chối):

| Service | Các endpoint ghi bị chặn với FD1 sau `TRANSFER` | HTTP Status | `code` trong `ProblemDetails` |
|---|---|---|---|
| **ApplicationWorkflow** | `POST /api/v1/applications/{id}/comments`<br>`POST /api/v1/applications/{id}/comments/{commentId}/withdraw`<br>`POST /api/v1/applications/{id}/request-revision`<br>`POST /api/v1/officer/applications/{id}/confirm-readiness`<br>`POST /api/v1/officer/applications/{id}/officially-received` | `403` | `application.forbidden` |
| **DocumentForm** | `POST /api/v1/officer/submissions/{id}/request-revision`<br>`POST /api/v1/officer/submissions/{id}/confirm-readiness`<br>`POST /api/v1/officer/submissions/{id}/annotate-docx` | `403` | `document.application_forbidden` |

### 1.3. Bảo vệ race condition khi FD1 thao tác `annotate-docx` đúng lúc `TRANSFER`
- `SaveOfficerAnnotatedDocxCommand` chạy bước kiểm tra quyền ghi lại (`VerifyWriteAccess`) **ngay sau khi upload file DOCX** và trước khi cập nhật submission (`AnnotateDocx` + `SaveChangesAsync`).
- Nếu hồ sơ vừa chuyển sang FD2 trong lúc upload, Backend hủy cập nhật DB, **tự xóa blob vừa upload** (tránh rác trên Storage) và trả `403 ProblemDetails` với `code = "document.application_forbidden"`.

---

## 2. Hướng dẫn tích hợp cho Frontend

1. **Không thay đổi DTO / payload:** Schema `ApplicationDto`, `ApplicationSubmissionDto`, `ReviewResultDto` giữ nguyên.
2. **Xử lý khi gặp HTTP `403` lúc officer đang mở màn chi tiết hồ sơ:**
   - Nếu `problem.code === "application.forbidden"` hoặc `problem.code === "document.application_forbidden"`, FE nên refetch `GET /api/v1/officer/applications/{id}` (request này luôn nhận `Cache-Control: no-store`).
   - Sau refetch, dựa vào `canMutate === false` và `assignedOfficerId` mới để chuyển màn hình của FD1 sang **chỉ đọc**, giữ nguyên hiển thị lịch sử ghi chú/phiên bản/tệp đính kèm, và vô hiệu hóa các nút ghi (nhận xét, rút ghi chú, yêu cầu bổ sung, xác nhận giấy tờ, tiếp nhận chính thức, ghi chú DOCX).
3. **Làm mới tab/cache:** Không cần thêm query cache-buster ở FE cho các endpoint đọc đã liệt kê ở mục 1.1 vì Backend đã trả `Cache-Control: no-store`.

---

## 3. Phạm vi kiểm thử đã thực hiện

- **Build giải pháp (Release):** `0 errors, 0 warnings`.
- **Unit Test (`WardMate.UnitTests`):** **340/340 PASS**, trong đó có 4 test mới (`OfficerTransferAccessTests`, `OfficerAnnotateTransferTests`) bao phủ logic chuyển giao FD1 → FD2, giữ quyền đọc/lịch sử bình luận, chặn ghi `403`, và xóa blob mồ côi khi `annotate-docx` mất quyền sau upload *(mức unit test với fake store/blob, không gọi DB/HTTP thật)*.
- **Kiểm thử trên Azure sau deploy:** Đã xác nhận `wardmate-application-workflow` và `wardmate-documentform` ở trạng thái `Healthy` / `Running` và `/health/ready` qua Gateway trả `HTTP 200`. Luồng tích hợp đầy đủ bằng tài khoản FD1 / Manager / FD2 trên Azure hiện chờ FE/QA chạy kiểm tra thực tế trên môi trường mới deploy.
