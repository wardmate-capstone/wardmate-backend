# Bàn giao FE WardMate · Sửa màn hình Xem tài liệu tham vấn (sau cập nhật BE 01/12/2026)

**Bối cảnh:** Khi chuyên viên tham vấn mở mục `Tham vấn chuyên môn` (`/officer?section=consultations`) và bấm **Xem tài liệu**, modal `Tài liệu tham vấn` gọi `GET /api/v1/applications/{id}/consultations/document-access` trả **200 OK** (`allowed: true`) nhưng màn hình chỉ hiện nút tên tệp (ví dụ `TK1-TS.docx`) mà chưa hiện nội dung; và khi bấm vào tệp tờ khai Word trước đó lại bị BE trả **403 `document.application_forbidden`**.

Tài liệu này tổng hợp những gì **BE đã sửa** trên nhánh `kha` (2 nhóm `DOC-CONSULT-READ-01` và `STAFFING-CONSULT-MULTI-01`) và **các đầu việc FE (`wardmate-frontend`) cần cập nhật** tương ứng.

---

## 1. Tóm tắt thay đổi phía BE (đã push lên `kha`)

### 1.1. Mở quyền chỉ đọc tải tờ khai DOCX cho chuyên viên tham vấn (`DOC-CONSULT-READ-01`)
- **Endpoint:** `GET /api/v1/officer/submissions/{submissionId}/download-docx` (`WardMate.Services.DocumentForm`)
- **Trước đây:** `ApplicationAccess.OfficerSubmission` chỉ cho phép cán bộ đang phụ trách (`assignedOfficerId == userId`), nên chuyên viên tham vấn bấm xem tờ khai DOCX bị **403 `document.application_forbidden`**.
- **Hiện tại:** Với thao tác **chỉ đọc** (`DownloadDocx`), BE cho phép:
  1. Cán bộ đang thụ lý hồ sơ (`assignedOfficerId == userId`),
  2. Cán bộ cùng phường xem chỉ đọc theo `DOC-READ-WARD-01` (hồ sơ khác `DRAFT`, không phải của chính mình),
  3. **Chuyên viên đang có phiếu tham vấn chưa đóng** hợp lệ (khớp `assignmentVersion` và `applicationVersion`) thông qua `CheckConsultationAccess`.
- **Không đổi:**
  - `PUT /api/v1/officer/submissions/{submissionId}/annotate-docx` (ghi chú DOCX) và các endpoint quyết định (`request-revision`, `confirm-readiness`) vẫn **khóa cứng** chỉ cho cán bộ đang thụ lý.
  - `GET /api/v1/applications/{id}/contents`, `/supporting-documents/{id}/download`, `/file-versions` và `/file-versions/{fileVersionId}/download` tiếp tục hỗ trợ chuyên viên tham vấn ở chế độ chỉ đọc.

### 1.2. Cho phép tham vấn lại cùng chuyên viên nhiều lần (`STAFFING-CONSULT-MULTI-01`)
- `POST /api/v1/applications/{id}/consultations` và `POST /api/v1/applications/{id}/consultations/{consultationId}/dispatch` **không còn chặn `409 consultation.already_open`** khi chuyên viên đó đã có phiếu `OPEN` hoặc `ANSWERED` trên cùng hồ sơ.
- Các quy tắc còn lại giữ nguyên: tối đa 1 yêu cầu `PENDING_DISPATCH` cho mỗi `(applicationId, assignmentVersion)`, mỗi phiếu trả lời 1 lần (`OPEN` → `ANSWERED`), và `document-access` chỉ cần còn ít nhất 1 phiếu chưa đóng khớp phiên bản.

> **Lưu ý môi trường:** Hai thay đổi trên cần deploy image mới của `WardMate.Services.ApplicationWorkflow` (kèm SQL `docs/sql/workflow-allow-multiple-specialist-consultations.sql` hoặc EF migration `AllowMultipleSpecialistConsultations`) và `WardMate.Services.DocumentForm`.

---

## 2. Công việc FE cần làm

Phạm vi chính nằm ở `src/components/staffing/ConsultationsView.tsx` (component `ConsultationDocuments`, `ConsultationCards`, `DispatchDialog`, `ConsultationPanel`).

### Việc 1 (Ưu tiên cao) — Tự động mở preview & cải thiện UX modal `Tài liệu tham vấn`
**Nguyên nhân hiện tượng "API 200 mà không hiện gì":**
- Hiện tại `ConsultationDocuments` gọi `staffingApi.documentAccess(applicationId)` và `documentFormApi.getContents(applicationId)` rồi chỉ render danh sách `<Button>{d.fileName}</Button>` (`TK1-TS.docx`), không tự động chọn tệp để render `<DocumentFilePreview />` và cũng không có chỉ dẫn là người dùng phải bấm vào tên tệp.
- Trong lúc modal mở, `access` poll mỗi 15 giây (`refetchInterval: 15000`) khiến tab Network liên tục thấy `document-access` `200 OK` trong khi phần thân modal đứng yên.

**Yêu cầu sửa ở `ConsultationDocuments` (`ConsultationsView.tsx`):**
1. **Tự động chọn tệp khả dụng đầu tiên ngay khi `contents.data` tải xong:**
   - Gộp danh sách từ `contents.data.submissions` (`form: true`) và `contents.data.supportingDocuments` (`form: false`).
   - Khi `access.isSuccess && access.data.allowed && contents.data` và chưa có `selected` (hoặc `selected.version !== access.data.version`), tự động đặt `selected` là tệp đầu tiên có `fileExists === true` (ưu tiên `submissions` trước, nếu không có thì lấy `supportingDocuments`).
   - Nhờ đó vừa bấm **Xem tài liệu**, modal lập tức tải và dựng bản xem trước DOCX/PDF/ảnh mà không bắt người dùng đoán phải bấm thêm vào tên tệp.
2. **Hiển thị rõ trạng thái danh sách tệp:**
   - Tách nhãn hoặc badge phân biệt **Tờ khai** (`submissions`) và **Giấy tờ đính kèm** (`supportingDocuments`).
   - Đánh dấu nút đang chọn (`variant={isSelected ? 'primary' : 'outline'}`), thêm chữ chỉ dẫn ngắn gọn khi có nhiều tệp (ví dụ: *"Chọn tệp bên dưới để xem trước"*).
   - Nếu cả `submissions` và `supportingDocuments` đều rỗng, hiển thị `EmptyState` (*"Hồ sơ chưa có tệp đính kèm hoặc tờ khai."*).
   - Nếu tất cả tệp đều có `fileExists === false`, thông báo rõ tệp hiện không còn trên kho lưu trữ thay vì chỉ hiện nút bị mờ.

### Việc 2 (Bắt buộc) — Cập nhật `accessDeniedMessage` khi tải tờ khai Word
Trong `ConsultationsView.tsx` (dòng 19), `DocumentFilePreview` đang truyền thông báo cứng:
> *"API tải tờ khai Word hiện chỉ cho cán bộ phụ trách hồ sơ truy cập, chưa hỗ trợ chuyên viên tham vấn..."*

Sau bản sửa `DOC-CONSULT-READ-01`, chuyên viên tham vấn **đã tải được tờ khai Word qua `officerDownloadSubmission`**. FE cần đổi câu này thành thông báo phản ánh đúng nguyên nhân 403 mới:
- **Gợi ý nội dung:** *"Không còn quyền xem tờ khai tham vấn (phiếu tham vấn đã đóng hoặc hồ sơ đã chuyển phiên bản/người phụ trách mới). Vui lòng tải lại danh sách tham vấn."*
- Khi `binary.error` trả 403/404, nên cho phép refetch lại `access` hoặc đóng/làm mới modal để cập nhật trạng thái quyền mới nhất.

### Việc 3 (Khuyến nghị) — Bổ sung tab/khối tóm tắt thông tin hồ sơ & checklist (chỉ đọc)
Hiện modal `Tài liệu tham vấn` chỉ hiển thị file (`contents`), chưa hiển thị dữ liệu hồ sơ công dân đã khai:
- Nếu tài khoản chuyên viên có quyền `workflow.read`, FE có thể gọi `workflowApi.getOfficerApplication(applicationId)` (`GET /api/v1/officer/applications/{id}`) ở chế độ **chỉ đọc** để hiển thị trong modal (có thể chia 2 khối hoặc 2 tab: **Tài liệu & Tờ khai** | **Thông tin hồ sơ**):
  - Mã hồ sơ (`applicationCode`), tên thủ tục (`procedureTitle`), trường hợp (`caseCode` / `caseName`), trạng thái (`status`), cán bộ đang phụ trách (`assignedOfficerName`).
  - Dữ liệu tờ khai trực tuyến (`formData`) và danh sách thành phần hồ sơ (`checklists` — tên giấy tờ, hình thức nộp, số lượng bản).
- **Lưu ý phòng lỗi:** Nếu `getOfficerApplication` trả `403`/`404` (trường hợp tài khoản chỉ có quyền `workflow.consultation.respond` mà không có `workflow.read`), phần thông tin tóm tắt chỉ ẩn đi hoặc hiện ghi chú nhẹ, **không được chặn** phần xem tài liệu (`DocumentFilePreview` vẫn hoạt động bình thường nhờ `document-access`).

### Việc 4 (Tuỳ chọn) — Giảm polling thừa & hỗ trợ `file-versions` nếu cần
- **Polling `document-access`:** Có thể bỏ `refetchInterval: 15000` (hoặc tăng lên 60s) và chỉ kiểm tra lúc mở modal (`refetchOnMount: 'always'`), khi đổi focus cửa sổ (`refetchOnWindowFocus`) và ngay trước lúc tải file bên trong `load(signal)` — vừa tránh spam request `document-access` trong Network tab vừa giữ nguyên kiểm tra an toàn trước khi tải binary.
- **Lịch sử phiên bản tệp:** Nếu cần hiển thị nhãn *"Mới cập nhật"* hoặc đối chiếu bản chụp theo đúng lần nộp `access.data.version`, FE có thể tái sử dụng `documentFormApi.listFileVersions(applicationId, access.data.version)` và `downloadFileVersion` (đã hỗ trợ chuyên viên tham vấn từ `DOC-FILEVER-01`).

### Việc 5 — Kiểm tra tương thích UI với `STAFFING-CONSULT-MULTI-01` (tham vấn nhiều lần)
- Trong `DispatchDialog` và `ConsultationPanel` (`ConsultationsView.tsx`): đảm bảo danh sách chuyên viên ứng viên không lọc/khóa nhầm chuyên viên chỉ vì chuyên viên đó đang có phiếu `OPEN` hoặc `ANSWERED` trên cùng hồ sơ (dựa hoàn toàn vào `eligible` và `blockingReasons` từ `GET .../specialist-candidates`).
- Trên `ConsultationCards`: khi cùng một chuyên viên có nhiều thẻ tham vấn cho cùng `applicationId`, nút **Xem tài liệu** hiển thị độc lập trên từng thẻ còn `status !== 'CLOSED'`; chỉ khi **tất cả** phiếu của chuyên viên trên hồ sơ đó đã `CLOSED` thì `document-access` mới trả `403`.

---

## 3. Checklist nghiệm thu (QA) sau khi cập nhật FE + deploy BE
1. **Tự động hiện nội dung khi bấm `Xem tài liệu`:** Chuyên viên được hỏi mở modal → `document-access` (`200`), `contents` (`200`), tự động gọi `GET /api/v1/officer/submissions/{id}/download-docx` (`200`) và dựng bản xem trước `TK1-TS.docx` ngay trong modal mà không cần bấm thêm.
2. **Xem nhiều loại tệp:** Chuyển qua lại giữa tờ khai `.docx` và giấy tờ đính kèm (`.pdf`, `.jpg`, `.png`) hoạt động bình thường; nút đang chọn được tô sáng.
3. **Chế độ chỉ đọc được bảo toàn:** Tài khoản chuyên viên tham vấn **không thấy** nút sửa/ghi chú/yêu cầu bổ sung/duyệt hồ sơ; nếu gọi trực tiếp `PUT .../annotate-docx` thì BE vẫn trả `403`.
4. **Đóng tham vấn:** Sau khi Manager đóng phiếu tham vấn cuối cùng của chuyên viên (`CLOSED`), chuyên viên bấm lại tải tệp hoặc mở modal phải nhận thông báo hết quyền đọc (`403`) theo đúng nội dung mới.
5. **Tham vấn nhiều lần cùng chuyên viên:** Manager/cán bộ gửi thêm lượt tham vấn cho cùng chuyên viên khi phiếu cũ vẫn đang `OPEN` hoặc `ANSWERED` → thành công, không còn lỗi `409 consultation.already_open`.

---

## 4. Phần bổ sung từ `PROD-RUNBOOK-1201` (Quét CCCD, Trợ lý Một cửa, Lịch ngày nghỉ, Email OTP)

Ngoài phần **Xem tài liệu tham vấn**, BE vừa xử lý thêm các mục theo runbook production ngày 01/12/2026 (`PROD-RUNBOOK-1201`). Dưới đây là các việc **FE cần sửa** và **các điểm cần kiểm thử lại**:

### 4.1. Quét CCCD (`POST /api/v1/ai-ocr/cccd/extract`) — **FE CẦN SỬA TIMEOUT**
- **Nguyên nhân FE dừng sau 15 giây:**
  - `createJwtClient` (`src/lib/api/createJwtClient.ts`, dòng 27) dùng `timeout` mặc định **15.000 ms (15 giây)**.
  - Trong `src/lib/api/aiOcr.ts`, các API AI khác đã tự tăng `timeout` (`chat`: `75000`, `dossierAssist`: `65000`, `uploadPdf`: `120000`), **riêng `cccdExtract` (dòng 394–402) chưa truyền `timeout`**, nên Axios tự hủy request đúng 15 giây khi AIOCR/Gemini đang xử lý ảnh 1 mặt hoặc 2 mặt (hoặc lúc cold start).
- **Cập nhật phía BE (`GeminiAssistant.cs`):**
  - BE đã đặt tổng deadline cho mỗi lượt gọi Gemini là `Gemini:TotalTimeoutSeconds` (mặc định **85 giây**, kẹp 10–180 giây — ngắn hơn `ActivityTimeout` 100 giây của YARP Gateway) để luôn kịp trả lỗi có cấu trúc `504 ai.timeout` thay vì bị Gateway cắt ngang, đồng thời ghi log `DurationMs` + `ErrorCode` phục vụ theo dõi.
- **Việc FE cần làm trong `src/lib/api/aiOcr.ts` (hàm `cccdExtract`) & `CccdOcrScanModal.tsx`:**
  1. Truyền **`timeout: 95000`** (hoặc tối thiểu `90000` ms — lớn hơn deadline 85s của BE để nhận được JSON lỗi `504 ai.timeout` hoặc kết quả 200 kể cả khi cộng thêm thời gian tải ảnh multipart qua gateway).
  2. Trong nhánh `catch` của `cccdExtract`, kiểm tra `axios.isAxiosError(err) && err.code === 'ECONNABORTED'` (hoặc status `504`) để hiện thông báo thân thiện *(ví dụ: "Hệ thống quét CCCD phản hồi quá lâu. Bạn có thể thử lại hoặc nhập thông tin thủ công.")* thay vì lỗi timeout kỹ thuật, và giữ nguyên đường nhập thủ công trong `CccdOcrScanModal.tsx`.
  3. Kiểm thử lại cả quét 1 mặt và 2 mặt trên production (lượt đầu sau khi nghỉ và lượt tiếp theo).

### 4.2. Trợ lý Một cửa — Câu trả lời khi chưa tìm thấy hướng dẫn (`ChatService.NoSourceAnswer`)
- **BE đã sửa:** bỏ cụm từ nội bộ `"Knowledge Base"`, thay bằng:
  > *"Mình chưa tìm thấy hướng dẫn phù hợp cho câu hỏi của bạn. Bạn có thể tra cứu trong danh mục Thủ tục hành chính trên WardMate hoặc hỏi Bộ phận Một cửa của phường/xã bạn đã chọn."*
- **Việc FE:** không cần sửa code DTO/parser (vẫn trả `grounded: false`, `citations: null`, `relatedProcedures: []`). Sau khi BE deploy `wardmate-aiocr`, mở **cuộc trò chuyện mới** (tin nhắn lịch sử cũ vẫn giữ nguyên nội dung cũ lúc tạo) để kiểm tra câu chữ mới, rồi kiểm tra lại sau khi nạp dữ liệu tri thức phường để xác nhận RAG vẫn trả theo nguồn bình thường.

### 4.3. Lịch ngày nghỉ — Thiếu họ tên người khai báo (`createdByName` / `cancelledByName`)
- **BE đã sửa:**
  - `IAM` (`UserDirectory.Access` / `DisplayNameOf`): cắt khoảng trắng `Profile.FullName` và **fallback sang `Username`** khi tài khoản (như `IT_ADMIN` / `MANAGER` seed) chưa có `UserProfile` hoặc `FullName` rỗng, nên bản ghi mới tạo/hủy sẽ luôn có `createdByName` / `cancelledByName`.
  - `Workflow` (`CalendarClosureService`): chuẩn hóa trim tên trước khi lưu.
  - Có script SQL 2 bước idempotent `docs/sql/workflow-calendar-closure-name-backfill.sql` để vận hành chạy bù tên cho các bản ghi ngày nghỉ cũ còn null/trống.
- **Việc FE:** giữ nguyên logic đọc `createdByName` và `cancelledByName` với fallback `"Tài khoản <8 ký tự đầu>"` cho các bản ghi lịch sử của tài khoản đã xóa. Sau khi BE deploy IAM + Workflow (và chạy SQL backfill nếu có), kiểm tra lại danh sách `GET /api/v1/staffing/closures?from=…&to=…`:
  - Tạo 1 ngày nghỉ thử và hủy thử → `createdByName` và `cancelledByName` phải hiện đúng tên (không còn `"Tài khoản …"`).

### 4.4. Email OTP (`503 iam.email_unavailable`)
- **Xác nhận:** không phải lỗi code FE hay code IAM; đây là lỗi cấu hình môi trường (`Email__Enabled=true` + thông số SMTP chưa bật trên Azure Container App `wardmate-iam`).
- **Việc FE sau khi vận hành cấu hình SMTP cho `wardmate-iam`:** kiểm thử cả luồng **Quên mật khẩu** và **Đổi mật khẩu khi đã đăng nhập** với `POST /api/v1/auth/password-otp/request` (`202`), xác nhận thư đến hộp thư, `POST /api/v1/auth/password-otp/verify-and-change` (`200`), và OTP dùng rồi bị từ chối khi gửi lại.
