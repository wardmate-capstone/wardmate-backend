> Cập nhật 2026-10-14: chủ dự án đã yêu cầu gỡ bộ test và script kiểm thử khỏi repository. Các kết quả kiểm thử bên dưới là lịch sử; không còn chạy được các script cũ. Dùng Swagger và `docs/api-guide.md` để kiểm tra thủ công.

> Cập nhật 16/10/2026 — Luồng hiện hành là kiểm tra giấy tờ → DOCUMENTS_READY, không có approve/reject mới. Các mục ghi lịch sử task cũ không còn là hợp đồng của hai endpoint đã bỏ. Xem mục confirm-readiness bên dưới; chỉ áp dụng sau khi deploy đồng bộ Workflow, DocumentForm, Analytics và migrate Workflow/IAM.


# WardMate — Chức năng và hướng dẫn sử dụng API theo Service

## WF-WS — Lịch cán bộ và đơn nghỉ Word (source local 05/11/2026)

25 thao tác mới dưới `/api/v1/staffing`. Dùng JWT IAM. FE lấy phường và vai trò từ phiên đăng nhập. Thành công trả 200; lỗi nghiệp vụ có `code`, `title`, `traceId`. Các thao tác quản lý lịch cần MANAGER và `workflow.staffing.manage`; các thao tác nháp, xác nhận và đề nghị đổi ca cần FRONT_DESK_OFFICER và `workflow.leave.request`. Cả hai nhóm đều cần `workflow.staffing.read`. Giờ gửi kèm offset, ví dụ `2026-12-02T08:00:00+07:00`.

| Method và đường dẫn sau tiền tố | Người gọi, đầu vào, kết quả và cách xử lý |
|---|---|
| GET /capabilities | Khi vào màn hình, xem `wordRequired`, `templateConfigured`, `maxDocxBytes`. templateConfigured xác nhận có mẫu đang hoạt động trong DB hoặc cấu hình Azure. |
| GET /leave-templates/current | Cán bộ và Manager lấy `{versionId, sha256}` của mẫu đơn đang áp dụng cho phường. Hệ thống ưu tiên đọc mẫu active từ database của phường; nếu chưa có trong database thì tự động fallback về cấu hình chung/cũ trên Azure. Thiếu cấu hình/chưa có mẫu trả 503 `leave.template_unavailable`. |
| GET /leave-templates/{id}/docx | Tải file DOCX mẫu đang áp dụng theo versionId. Dành cho cả cán bộ và Manager cùng phường. Trả file DOCX binary (`don-nghi.docx`). Nếu versionId không thuộc phường hoặc không tồn tại trả 404 `leave.not_found`. |
| POST /leave-templates | **Manager phường upload mẫu đơn Word mới**. Header: `Authorization: Bearer <token>`, multipart form-data trường `file` (`.docx` hoặc `.doc`, dung lượng ≤ 10 MiB). `.docx`: OpenXML zip hợp lệ, không macro/VBA/link ngoài. `.doc`: OLE2 binary hợp lệ, có stream `WordDocument`, không có stream `_VBA_PROJECT`. Thành công trả 200 `WardLeaveTemplateView {id, wardCode, sha256, sizeBytes, fileName, uploadedBy, uploadedByName, uploadedAtUtc, isActive=true}`. Mẫu cũ của phường tự động chuyển sang `isActive=false`. 403 nếu không phải Manager, 413 nếu quá 10 MiB, 415 nếu không phải file Word hợp lệ. |
| GET /leave-templates | **Manager xem lịch sử các mẫu đơn đã tải lên** của phường. Trả về mảng `WardLeaveTemplateView[]` sắp xếp theo thời gian tải lên giảm dần (mẫu mới nhất ở đầu). |
| POST /leave-drafts | Cán bộ gửi JSON `{startsAt,endsAt,reason,templateVersionId}` và header `Idempotency-Key` là UUID. Nhận `id,version,metadataVersion,documentRevisionId` và bản sao riêng của mẫu. Từ 16/12/2026: khoảng xin nghỉ phải có ít nhất một ca làm còn hiệu lực (ngày lễ/không ca ở giữa được bỏ qua) và giờ bắt đầu không ở quá khứ (`400 leave.start_in_past`) (`400 leave.no_scheduled_shift` nếu chưa có lịch). Mất response thì gửi lại cùng key/body. |
| GET /leave-drafts | Danh sách nháp cá nhân chưa nộp; `page=1&pageSize=20`, tối đa 100 dòng/trang; trả items/page/pageSize/total. |
| GET /leave-drafts/{id} | Chủ đơn đọc metadata/version trước khi sửa. Nháp khác người/phường trả 404. |
| PATCH /leave-drafts/{id} | JSON `{startsAt,endsAt,reason,expectedVersion}`; trả version và metadataVersion mới. Từ 16/12/2026: khoảng nghỉ mới phải có ít nhất một ca làm còn hiệu lực và giờ bắt đầu không ở quá khứ (`400 leave.start_in_past`) (`400 leave.no_scheduled_shift`). Phải lưu lại Word trước khi nộp. 409 thì mở lại nháp. |
| DELETE /leave-drafts/{id}?expectedVersion=… | Chủ đơn xóa nháp chưa nộp bằng version hiện tại. Trả thông tin nháp đã xử lý. Không cho xóa bản đã nộp. |
| GET /leave-drafts/{id}/docx | Chủ đơn lấy binary riêng cho editor, tải cùng metadata trước khi chỉnh sửa. |
| PUT /leave-drafts/{id}/docx | Multipart `file,expectedVersion,metadataVersion`. Trả revision và version mới. 413 quá 10 MiB, 415 DOCX không hợp lệ, 409 nháp đã thay đổi. Giữ nội dung trên editor khi lưu lỗi. |
| POST /leave-drafts/{id}/submit | JSON `{expectedVersion,documentRevisionId,metadataVersion}` và header `Idempotency-Key`. Trả `leaveId,status=PENDING,version,submittedAtUtc`. Kiểm tra lại khoảng nghỉ còn ít nhất một ca làm hiệu lực và giờ bắt đầu chưa qua (`400 leave.start_in_past`, từ 16/12/2026) (`400 leave.no_scheduled_shift` nếu ca đã bị hủy trước khi nộp). Bản sao mẫu chưa chỉnh sửa hoặc metadata cũ trả 409. Dùng cùng key/body để lấy lại biên nhận sau mất kết nối. |
| GET /leaves/{id} | Chủ đơn hoặc Manager cùng phường đọc `leave,hasSubmittedDocx,submittedRevisionId,sha256`. Dùng leaveId, không dùng draftId. Đơn cũ có hasSubmittedDocx=false. |
| GET /leaves/{id}/submitted-docx | Chủ đơn hoặc Manager đọc đúng binary đã nộp. Có thể so SHA-256 với detail. Không hiển thị nút tải cho đơn cũ không có Word. |
| GET /leaves/{id}/shift-impact | Manager xem các ca chưa hủy và phần thời gian giao với kỳ nghỉ, trả mảng rỗng nếu không giao. API /impact vẫn trả các hồ sơ cán bộ đang giữ. |
| GET /schedules/{month} | Dùng ngày đầu tháng như 2026-12-01. Manager đọc ca chính thức, draft, nghỉ đã duyệt, ngày đóng cửa, xác nhận và baseFingerprint; cán bộ chỉ xem lịch của mình. |
| GET /week-pattern | Manager đọc version và entries của mẫu tuần. Phiên bản 0 nếu phường chưa lưu. |
| PUT /week-pattern | Manager gửi `{expectedVersion,entries:[{day,start,end,officerId}]}`; day theo .NET DayOfWeek (0 Chủ nhật), start/end là giờ địa phương. Tối đa 200 dòng. Từ 16/12/2026: mỗi cán bộ một ngày tối đa 2 ca và tổng không quá 8 giờ (`400 schedule.daily_hours_exceeded`), cả tuần không quá 48 giờ (`400 schedule.weekly_hours_exceeded`); ca có end < start được tính là vắt qua nửa đêm. 409 thì tải lại. |
| GET /schedules/{month}/preview | Manager xem trước ca từ mẫu tuần; thêm `copyFrom=2026-11-01` để sao chép theo ngày trong tháng. Trả slots, closures, conflicts, baseFingerprint; chưa ghi ca (tối đa 2000 ca/tháng). |
| POST /schedules/bulk-assign | Manager xếp lịch hàng loạt theo `year`, `month`, khung giờ 2 ca (`>= 8h/ngày`), `daysOfWeek` (mặc định T2–T6) và chọn tất cả (`applyToAllOfficers: true`) hoặc một số cán bộ (`officerIds`). Truyền `saveDraft: false` để xem trước bảng thống kê từng cán bộ, `saveDraft: true` để lưu thẳng vào bản nháp `DRAFT`. Xem chi tiết bên dưới. |
| PUT /schedules/{month}/draft | Manager gửi `{expectedVersion,baseFingerprint,slots,reason}`; mỗi slot có shiftId, officerId, startsAt, endsAt, shiftVersion. Dùng ID ổn định từ preview hoặc UUID mới khi thêm ca, giữ ID/version ca cũ. Gửi toàn bộ danh sách dự kiến; tối đa 2000 ca. Ngày có ca bị thêm/sửa có tổng không quá 8 giờ (từ 16/12/2026, trước đây là tối thiểu 8 giờ) và tuần Thứ Hai–Chủ Nhật (UTC+7) không quá 48 giờ; ngày không sửa (ví dụ còn lại sau khi duyệt nghỉ 1 ca) được giữ nguyên. Ca cũ bị bỏ khỏi danh sách sẽ được hủy lúc công bố. |
| POST /schedules/{month}/publish | JSON `{revisionId,expectedVersion,allowClosure,reason}`. Manager kiểm tra preview trước khi gửi. 200 khi cả đợt đã ghi; 409 nếu ca/nghỉ/phiên bản/xung đột giờ làm (8h/ngày, 48h/tuần) phát sinh, 422 khi cán bộ không đủ điều kiện. |
| GET /schedules/{month}/history | Manager xem revision PUBLISHED và BASELINE của ca có sẵn lúc migrate. BASELINE có actorId rỗng (UUID toàn 0) vì không phải lần công bố của người dùng. |
| POST /schedules/{month}/confirm | Cán bộ gửi `{fingerprint}` từ baseFingerprint của **lịch cá nhân**. Trả biên nhận; gửi lại cùng lịch không nhân đôi. 409 thì tải lại. |
| GET /shift-change-requests | Danh sách **yêu cầu xin nghỉ theo ca làm** (`page`, `pageSize`, tùy chọn `status` = `PENDING`\|`APPROVED`\|`REJECTED`\|`CANCELLED`). Manager xem cả phường; cán bộ chỉ xem của mình. |
| POST /shift-change-requests | Cán bộ gửi yêu cầu **xin nghỉ theo ca làm** trong ngày bằng `{shiftId,expectedVersion,reason}` của ca tương lai (không cần file Word kể cả khi phường bật `wordRequired`). Trả yêu cầu `PENDING`. Chặn trùng ca đang chờ hoặc đã có đơn nghỉ phép giao nhau. |
| POST /shift-change-requests/{id}/decision | Manager gửi `{decision,reason}` (`APPROVED` hoặc `REJECTED`); cán bộ chủ đơn gửi `{decision:"CANCELLED",reason}` khi đơn còn `PENDING`. Khi Manager duyệt `APPROVED`: trong cùng giao dịch sẽ **hủy ca làm** đó (`CancelledAtUtc`) và **tạo `OfficerLeave` trạng thái `APPROVED`** khớp giờ ca (liên kết `leaveId`), đồng thời giữ lịch ngày đó hợp lệ khi chỉnh sửa các ngày khác. |
| GET /leaves/statistics | Thống kê lịch nghỉ theo tháng hoặc theo năm (`year=2026`, tùy chọn `month=1..12`, tùy chọn `officerId` cho Manager). Cán bộ chỉ xem số liệu của chính mình (`403` nếu truyền `officerId` khác); Manager xem toàn phường (hoặc lọc 1 cán bộ) kèm `monthlyBreakdown` 12 tháng khi xem theo năm. |

Cho FE: 401 đăng nhập lại, 403 kiểm tra quyền, 404 kiểm tra đúng ID và phạm vi, 409 tải lại version và giữ nội dung người dùng. Với 503 không thông báo đã lưu/nộp. `POST /leaves` cũ trả 409 `staffing.word_required` khi phường đã bật Word bắt buộc. Quyết định và lịch sử nghỉ dùng API cũ. Thông báo staffing là SYSTEM_ALERT trong ứng dụng, không giả lập đường dẫn đến hồ sơ công dân.

## Cập nhật backup sau phản hồi FE — 03/11/2026

Áp dụng code local mới, Azure cần deploy và nghiệm thu riêng. Các route/quyền IT_ADMIN giữ nguyên.

| API | Cách dùng và kết quả |
|---|---|
| POST `/api/v1/system/backups` | Quản trị tạo backup với JSON `{"serviceName":"<target đã cấu hình>","reason":"Sao lưu trước bảo trì"}`. 202 là Queued, chưa sao lưu xong. Thiếu runner/Blob trả 503; không retry POST tự động; kiểm tra danh sách trước khi tạo lại. |
| GET `/api/v1/system/backups` | Lọc service/status/from/to UTC, page/pageSize như trước. 200 là metadata; Succeeded chỉ có nghĩa dump đã upload, không bảo đảm file hiện còn hoặc đã restore. |
| GET `/api/v1/system/backups/{id}` | Theo dõi Queued/Running đến Succeeded hoặc Failed. Failed cần đọc errorCode, sửa cấu hình/công cụ rồi tạo job mới. |
| POST `/api/v1/system/backups/{id}/verify` | Không có body. Chỉ gọi với Succeeded/Verified. 200 Verified khi tải được file, khớp dung lượng/hash và pg_restore giải mã toàn archive. Không chứng minh restore vào database thành công. |

Verify trả 409 khi backup đang chạy hoặc một Verify/retention đang giữ khóa; thử lại sau.
404 `system.backup_file_missing`: file đã mất, kiểm tra storage và tạo backup mới.
400 size/checksum/invalid_archive: không dùng bản này để khôi phục; tạo lại backup thật.
503 storage/verifier/unavailable/timeout: operator sửa Blob hoặc pg_restore rồi xác minh lại.
Lỗi lần xác minh mới xóa VerifiedAtUtc cũ và trả metadata Succeeded + errorCode; FE phải đọc lại detail
và hiển thị “Chưa xác minh”, không giữ badge Verified. 401/403 vẫn do JWT/IAM/quyền hiện hành.
Không gửi token, connection string hay file database cho người dùng qua DTO.
Mặc định Verify giới hạn 1 GiB, toàn thao tác 5 phút; vượt dung lượng trả 400 system.backup_size_limit.
Chỉ operator tăng SystemBackups:MaxVerifyBytes sau khi cân đối dung lượng tạm; FE không tự chỉnh giới hạn.
Archive giả từ fallback cũ phải tạo lại; đổi trạng thái bằng tay không làm file hợp lệ.

## TASK-31–33 — Analytics và đánh giá công dân (21/10/2026)

Phần này mô tả code local mới; không xác nhận đã deploy Azure. AnalyticsSystem vẫn chứa
Notifications, bổ sung schema `analytics` với DbContext/migration riêng. Không truy vấn DB
Workflow/IAM từ Analytics. Swagger: `/api/analytics-system/swagger/index.html` qua Gateway,
hoặc `http://localhost:5006/swagger/index.html` khi chạy local bật Swagger.

### Cách hiểu số liệu trước khi tích hợp FE

- Số liệu **sự kiện theo ngày**, múi giờ `Asia/Ho_Chi_Minh` (UTC+7). Khoảng ngày gồm cả From/To.
  Không phải snapshot số hồ sơ đang nằm trong từng trạng thái. Không cộng Received + Ready
  để suy ra số hồ sơ duy nhất: một hồ sơ có thể được tiếp nhận và xác nhận trong cùng ngày.
- `receivedCount`: hồ sơ chuyển DRAFT → SUBMITTED lần đầu trong ngày;
  `resubmittedCount`: số lượt NEED_REVISION → SUBMITTED;
  `revisionRequestedCount`: số lượt yêu cầu bổ sung; `readyCount`: hồ sơ đạt DOCUMENTS_READY.
  `cancelledCount`: hồ sơ hủy. `legacyApprovedCount`/`legacyRejectedCount` chỉ phản ánh lịch sử cũ,
  không cộng vào Ready và không khôi phục API phê duyệt cũ.
- Cán bộ được ghi nhận bằng người thực hiện sự kiện (`ChangedBy`), không phải người đang được giao
  hồ sơ tại thời điểm chạy job. `averageElapsedMinutes` tính từ lần nộp đầu đến DOCUMENTS_READY,
  bao gồm thời gian công dân bổ sung và chờ; **không phải số phút cán bộ trực tiếp làm việc**.
  Bình quân có trọng số theo `durationSampleCount`, thiếu mẫu trả null.
- Workflow chưa có deadline chuẩn hóa: `onTimeRate` và `lateRate` trả null,
  `timelinessStatus=UNAVAILABLE_NO_WORKFLOW_DEADLINE`. FE hiển thị “Chưa có dữ liệu hạn xử lý”,
  không hiển thị 0%/100%. Không suy deadline từ ProcessingTimeSummary hoặc ApprovedAt cũ.
- `coverage.missingDates` cho biết ngày chưa từng tổng hợp thành công; biểu đồ có điểm 0 cho ngày
  đó nhưng FE phải đánh dấu thiếu dữ liệu. `oldestSourceAtUtc`/`latestRefreshAtUtc` cho biết độ mới.
  Nếu job lỗi, số liệu cũ được giữ lại. Ngày hiện tại có thể chưa đầy đủ đến cuối ngày.
- ID cán bộ/thủ tục là ID liên service. FE lấy tên qua API mà người dùng có quyền; backend không
  đọc chéo database để lấy tên. Dữ liệu lịch sử thiếu ward được lưu nhóm rỗng và không lộ cho Manager.

### Quyền và bộ lọc chung

Dashboard dùng Bearer JWT IAM và role **MANAGER**, chỉ xem phường hiện tại lấy từ IAM
`access-context` mỗi request. `PROCEDURE_MANAGER` không thay thế MANAGER. Không có tham số ward
để tự mở rộng quyền, không tin ward/role cũ trong token. IT_ADMIN chỉ có quyền job bên dưới,
không tự được đọc dashboard hoặc nhận xét của người dân.

Các API GET dashboard nhận `from=2026-10-01&to=2026-10-21`, tùy chọn `procedureId`.
Ngày bắt buộc, tối đa 366 ngày, From >= 2000-01-01, To không vượt hôm nay UTC+7.
Các danh sách có `page` (1–100000), `pageSize` (1–100, mặc định 20).
Ví dụ: `GET /api/v1/analytics/overview?from=2026-10-01&to=2026-10-21`.

Lỗi chung: 400 ngày/GUID/phân trang sai; 401 thiếu/hết hạn token hoặc tài khoản không khả dụng;
403 thiếu role/phường; 503 IAM không truy cập được. Sửa query, đăng nhập lại hoặc thử lại sau,
không bỏ kiểm tra quyền khi IAM lỗi. Lỗi nghiệp vụ trả ProblemDetails có `code`, `traceId`;
lỗi model binding trả ValidationProblemDetails, có thể không có `code`. Challenge JWT 401 có thể
không có JSON body, FE không được giả định mọi lỗi đều có body.

| Method / route | Ai gọi, lúc nào và FE dùng thế nào | Kết quả thành công / cách khắc phục sai dùng |
|---|---|---|
| GET `/api/v1/analytics/overview` | Manager mở các thẻ thống kê | 200 `{totals,coverage,onTimeRate,lateRate,timelinessStatus}`; kiểm tra coverage trước khi ghi “không có hồ sơ” |
| GET `/api/v1/analytics/trends` | Manager mở biểu đồ theo ngày | 200 `{items:[{date,totals}],coverage}`; khoảng ngày không phải UTC, tránh tự dịch thêm 7 giờ |
| GET `/api/v1/analytics/procedures` | Manager xem bảng theo thủ tục | 200 `{items:[{procedureId,totals}],page,pageSize,totalCount,coverage}`; sort Received giảm rồi ID để phân trang ổn định |
| GET `/api/v1/analytics/officers` | Manager xem bảng hiệu suất cán bộ | 200 `{items:[{officerId,readyCount,revisionRequestedCount,durationSampleCount,averageElapsedMinutes}],page,pageSize,totalCount,coverage}`; không gọi thời gian này là thời gian lao động trực tiếp |
| GET `/api/v1/analytics/feedback/summary` | Manager mở biểu đồ hài lòng | 200 `{totalCount,averageRating,satisfactionRate,ratingCounts}`; số sao 1–5 luôn đủ nhóm; không có đánh giá thì average/rate null |
| GET `/api/v1/analytics/feedback` | Manager đọc nhận xét thuộc phường | 200 danh sách phân trang FeedbackDto, sắp ngày mới nhất rồi ID; không trả citizenId, không có API công khai toàn bộ nhận xét |

Điểm trung bình = tổng sao / số lượt. `satisfactionRate` = 100 × số đánh giá 4–5 sao / số lượt,
khác với averageRating/5. Bộ lọc ngày feedback dùng **ngày gửi đánh giá**, không phải ngày nộp hồ sơ.

### Công dân gửi và xem đánh giá

Role **REGISTERED_CITIZEN**, danh tính lấy từ token đã xác minh và IAM hiện tại; không nhận applicantId
hoặc citizenId từ body.

1. `POST /api/v1/citizen/feedback/{applicationId}` — người dân bấm “Gửi đánh giá” sau khi hồ sơ
   đạt DOCUMENTS_READY hoặc OFFICIALLY_RECEIVED. JSON: `{"rating":5,"comment":"Hướng dẫn rõ ràng"}`.
   Rating là số nguyên 1–5; comment tùy chọn tối đa 2000 ký tự, trim, chuỗi trắng lưu null.
   Backend gọi Workflow bằng token người dùng và kiểm tra chủ hồ sơ, trạng thái, procedure/ward.
   Thành công 201 + Location, body `{id,applicationId,rating,comment,createdAtUtc}`.
   400 sai sao/comment/GUID; 404 hồ sơ không thuộc bạn/không tồn tại; 409 `feedback.not_ready`
   nếu không ở DOCUMENTS_READY/OFFICIALLY_RECEIVED; 409 `feedback.already_exists` nếu đã gửi (kể cả gửi đồng thời).
   503 nguồn Workflow lỗi/thiếu ward hợp lệ. Chưa gửi lại khi 409 trùng; gọi GET bên dưới.
2. `GET /api/v1/citizen/feedback/{applicationId}` — khi mở lại màn hình hồ sơ, lấy đánh giá của
   chính người đăng nhập. 200 FeedbackDto; 404 nếu chưa có hoặc thuộc người khác. GET đọc bản ghi
   của chủ sở hữu đã lưu, không cần gọi Workflow lại; vẫn xác minh IAM mỗi request.

Mỗi hồ sơ chỉ một đánh giá, hiện không có sửa/xóa. Đây là đánh giá trải nghiệm chuẩn bị giấy tờ,
không phải đánh giá kết quả giải quyết hành chính chính thức tại phường. FE hiển thị comment dạng
text đã escape, không render HTML từ người dùng. Nếu gặp 503 sau POST, có thể GET trước để biết
đánh giá đã lưu hay chưa thay vì tự gửi nhiều lần.

### Job tổng hợp và hợp đồng nội bộ

- `POST /api/v1/analytics/jobs/rebuild` — **IT_ADMIN** dùng khi backfill hoặc tính lại dữ liệu lịch sử.
  JSON `{"from":"2026-10-01","to":"2026-10-21"}`. 202 `{jobId}` chỉ nghĩa đã xếp hàng, chưa hoàn tất.
  400 khoảng ngày sai; 403 không phải IT_ADMIN; 503 `analytics.jobs_disabled` nếu job chưa bật.
- `GET /api/v1/analytics/jobs/{jobId}` — IT_ADMIN theo dõi job vừa tạo. 200 `{jobId,state,createdAtUtc}`.
  `Succeeded` mới là kết thúc thành công; `Scheduled` có thể đang chờ retry; `Failed` cần xem log vận hành
  rồi sửa kết nối/nguồn và chạy lại. 400 ID không hợp lệ; 404 job không tồn tại hoặc không phải job Analytics;
  503 nếu job tắt. Không trả tham số, stack trace hay secrets của Hangfire. Không mở Hangfire Dashboard công khai.
- `GET /internal/analytics/v1/daily?date=yyyy-MM-dd` — chỉ worker Analytics gọi trực tiếp Workflow,
  header `X-Analytics-Key` khớp `Analytics:ServiceKey` ít nhất 32 byte. Không dùng token công dân,
  không xuất Swagger công khai. 200 snapshot contractVersion=1 gồm các nhóm procedure/officer;
  không chứa formData, tên công dân, comment hay file. 401 key sai/chưa cấu hình, 400 ngày sai,
  503 nếu ngày vượt 100000 bản ghi lịch sử cần chia nhỏ nguồn. Không retry bằng cách bỏ key.

Job mặc định cron `15 1 * * *` (01:15 UTC+7), tính lại 7 ngày gần nhất kể cả hôm nay;
Hangfire retry tối đa 3 lần. Mỗi ngày thay thế hai bảng metric và watermark trong **một transaction**,
khóa advisory PostgreSQL ngăn hai worker ghi đè kết quả cũ. Có ngày thành công trước khi một ngày khác
lỗi: xem coverage; chạy lại cả khoảng an toàn. Dữ liệu được nhập/sửa lùi ngày ngoài lookback cần rebuild.
Không có cross-service FK, không coi job chạy là xác nhận dữ liệu đầy đủ nếu nguồn thiếu lịch sử.

### Cấu hình, migration và kiểm tra local

1. Analytics dùng `ConnectionStrings:AnalyticsDatabase`, hoặc fallback `NotificationsDatabase` của cùng
   service. Không dùng connection string của Workflow/IAM. Migration mới
   `20261021031538_AnalyticsMetricsAndCitizenFeedback` tạo schema analytics, ba bảng nghiệp vụ và
   `metric_refreshes`; lịch sử riêng `analytics.__AnalyticsMigrationsHistory`.
2. Apply EF với `--context AnalyticsDbContext`, Infrastructure project và API startup project;
   có thể dùng `Database:AutoMigrate=true` ở local. Schema Hangfire `analytics_jobs` được storage tạo
   khi bật job. Tài khoản DB cần quyền tạo schema/bảng lúc khởi tạo. Không tự apply Azure trong task này.
3. Cấu hình secret `ANALYTICS_SERVICE_KEY` giống nhau ở Workflow/Analytics, `ANALYTICS_JOBS_ENABLED=true`,
   `ANALYTICS_LOOKBACK_DAYS=7`, `ANALYTICS_CRON="15 1 * * *"`, JWT chung IAM và mật khẩu Notifications DB.
   `Workflow:BaseUrl` phải trỏ Workflow thật. Docker Compose hỗ trợ profile `analytics` dùng DB của
   AnalyticsSystem hiện có; không khởi chạy lại service khác ngoài nhu cầu tích hợp.
4. Process Hangfire phải chạy liên tục để thực hiện cron; môi trường scale-to-zero không bảo đảm lịch.
   Xem [tài liệu Hangfire](https://docs.hangfire.io/en/latest/background-methods/performing-recurrent-tasks.html).
5. Local: build Release toàn solution. Script smoke test `scripts/verify-analytics-local.py` đã gỡ ngày 29/10/2026 (CLEANUP-01) vì chỉ phục vụ test, không phục vụ vận hành.
   Kiểm tra thêm trên IAM thật trước bàn giao production; test mô phỏng không thay thế bước này.

FE kiểm tra theo thứ tự: IT_ADMIN chạy rebuild → đợi job Succeeded → Manager mở overview/trends/bảng
→ công dân gửi đánh giá hồ sơ của mình → Manager xem điểm và nhận xét. Thử thêm khác phường, sai chủ,
role bị thu hồi, rating 0/6, gửi trùng, IAM/Workflow mất kết nối và ngày chưa tổng hợp.

Tra cứu các điều kiện dữ liệu, quyền, trạng thái và giới hạn file tại
[Sổ tay ràng buộc hệ thống](system-constraints.md). Cập nhật hai tài liệu cùng nhau
khi thay đổi hành vi API hoặc quy tắc nghiệp vụ.
### Cập nhật 20/10/2026: Danh sách hồ sơ Cán bộ & Tra cứu QR công khai (TASK-OFFICER-LIST-QR-LOOKUP)

- **Danh sách hồ sơ cán bộ một cửa:** GET `/api/v1/officer/applications`
  - *Mục đích*: Cho phép cán bộ một cửa (`FRONT_DESK_OFFICER`) truy vấn toàn bộ hồ sơ trong phường được giao, bao gồm tất cả trạng thái (`DOCUMENTS_READY`, `READY_TO_SUBMIT`, `NEED_REVISION`, `APPROVED`, `REJECTED`, `CANCELLED`). Tự động loại trừ hồ sơ do chính cán bộ nộp (đảm bảo tính khách quan).
  - *Tham số query*: `status` (có thể truyền đơn lẻ hoặc danh sách phân cách bởi dấu phẩy như `DOCUMENTS_READY,NEED_REVISION`), `procedureId` (Guid), `applicationCode` (tìm kiếm theo mã đơn), `submittedFrom`/`submittedTo` (khoảng ngày nộp), `page` (mặc định 1), `pageSize` (mặc định 20, tối đa 100).
  - *Phản hồi thành công*: `200 OK` kèm `PagedResult<OfficerApplicationSummaryDto>`.
  - *Lỗi thường gặp*: 401 Unauthorized nếu thiếu token hoặc token hết hạn; 403 Forbidden nếu tài khoản không có quyền FRONT_DESK_OFFICER hoặc chưa được phân công phường công tác.

- **Tra cứu hồ sơ qua mã QR công khai:** GET `/api/v1/public/qr-lookup` và GET `/api/v1/public/qr-lookup/{**token}`
  - *Mục đích*: Cho phép người dân, cán bộ hoặc cơ quan kiểm tra quét mã QR in trên giấy tờ/tờ khai kết xuất để kiểm tra tính hợp lệ và xác thực của hồ sơ. Endpoint này hoàn toàn công khai (`AllowAnonymous`), không yêu cầu đăng nhập.
  - *Cách gọi*:
    + Qua query param: `GET /api/v1/public/qr-lookup?applicationId={id}` hoặc `GET /api/v1/public/qr-lookup?token={token}`
    + Qua path param: `GET /api/v1/public/qr-lookup/{token_hoặc_url}`
  - *Phản hồi thành công*: `200 OK` kèm `QrLookupResultDto` (`applicationId`, `submissionId`, `qrCodeValue`, `status`, `isValid`, `message`, `generatedAt`).
  - *Lỗi thường gặp*: 400 Validation nếu không truyền `applicationId` hoặc `token`; 404 NotFound nếu không tìm thấy mã QR trong hệ thống; 429 `qr.rate_limited` nếu một IP tra cứu quá 30 lần/phút.
  - *Từ 10/11/2026 (DOC-QR-06)*: chỉ khớp **chính xác** — GUID hồ sơ/đơn, URL QR có chứa GUID đó, hoặc nguyên chuỗi `qrCodeValue`. Không còn tìm theo chuỗi con (trước đây gõ `https` cũng trả về một hồ sơ bất kỳ). `status` không còn là `APPROVED`; `message` không nói "phê duyệt/đóng dấu" — xem mục "Tra cứu Thông Tin Hồ Sơ bằng Mã QR" bên dưới.

### Cập nhật kiểm tra liên service — 15/10/2026 (FLOW-REVIEW-001)

- **Tạo/sửa/xuất bản thủ tục:** POST `/api/v1/procedure-manager/procedures`,
  PUT `/api/v1/procedure-manager/procedures/{id}`, POST
  `/api/v1/procedure-manager/procedures/publish` và POST
  `/api/v1/procedure-manager/drafts/{id}/publish` dùng kiểm tra chung.
  Checklist tối đa 500 mục; mã duy nhất/tối đa 255/không dư khoảng trắng.
  CaseCode duy nhất/tối đa 100; checklist/form chỉ tham chiếu case có thật.
  FormCode/FormName tối đa 255, template không nhận GUID toàn số 0.
  Cùng FormCode được dùng ở hai case riêng, nhưng không lặp trong cùng case hoặc
  trùng form dùng chung. Sai dữ liệu trả 400 `validation.failed`; sửa payload rồi gửi lại.
  Bản nháp vẫn có thể lưu dữ liệu chưa hoàn chỉnh để tiếp tục đối soát; publish mới
  yêu cầu vượt qua các kiểm tra này. Success DTO/route/quyền không thay đổi.
- **Sửa checklist riêng:** PUT `/api/v1/procedure-manager/procedures/{id}/checklist`
  giữ body `{expectedUpdatedAt, decisionNumber, effectiveDate, items}`.
  Case hợp lệ vẫn được chấp nhận; timestamp cũ vẫn trả 409, phải tải lại trước khi lưu.
- **Nộp lại hồ sơ:** POST `/api/v1/applications/{id}/resubmit`, body gồm
  `expectedVersionNumber`, `formData`, `checklists`. Checklist không được chứa null
  hoặc ID trùng. BE kiểm tra payload trước khi gọi DocumentForm; sai trả 400 validation,
  thành công vẫn 200. Thiếu giấy tờ thật vẫn trả 422, không sửa thành COMPLETED để né lỗi.
- **Xác minh giấy tờ:** các API đánh dấu hoàn tất/nộp/nộp lại trả 503
  `application.documents_unavailable` nếu service tài liệu trả mảng/phần tử null hoặc ID
  rỗng/trùng. FE cho phép thử lại, báo traceId cho BE; không coi đây là thiếu file
  để bắt người dân upload lại toàn bộ.
- **Đọc giấy tờ/PDF:** GET `/api/v1/applications/{applicationId}/supporting-documents`,
  GET `/api/v1/supporting-documents/{documentId}/download`, GET
  `/api/v1/applications/{applicationId}/generated-documents`, GET
  `/api/v1/generated-documents/{documentId}/download`, cùng POST
  `/api/v1/applications/{applicationId}/generate-pdf` nay kiểm tra chính chủ trước.
  Tài khoản có thêm role FRONT_DESK_OFFICER vẫn đọc/xuất tài liệu hồ sơ mình nộp.
  Nếu không phải chủ hồ sơ, phải là cán bộ được giao đúng phường; ngoài phạm vi trả 404.
  PDF yêu cầu hồ sơ DOCUMENTS_READY (chưa sẵn sàng trả 409); không cấp quyền tự thẩm định.

Các thay đổi này không cần migration. Build lại ProcedureCatalog, ApplicationWorkflow
và DocumentForm để kiểm tra; không cần đổi JWT/role hoặc sửa dữ liệu database để né lỗi.

#### Kiểm tra Docker trước khi bàn giao Azure

1. Đăng nhập bằng các tài khoản thử: citizen, Front Desk phường A, Front Desk phường B,
   Procedure Manager. Dùng dữ liệu giả và giữ ID tạo ra để dọn dữ liệu thử theo nghiệp vụ.
2. Bóc tách PDF, lưu/đối soát draft, chọn category thật và kiểm tra checklist/cases/template.
   Thử case không tồn tại/mã checklist trùng: publish phải 400. Sửa hợp lệ rồi publish.
3. Citizen tạo hồ sơ chọn phường A và case. Xác nhận chỉ có checklist chung + case đã chọn.
   Sửa checklist thủ tục sau đó: checklist hồ sơ cũ phải giữ nguyên.
4. Thử hoàn tất/nộp khi chưa có file, sai template, sai số lượng hoặc loại bản sao:
   phải bị chặn. Điền/nộp form đúng template, upload giấy tờ thật rồi nộp hồ sơ.
5. FD phường B không được nhận/xem hồ sơ A. FD A tiếp nhận; cán bộ khác chưa được giao
   không được annotate/confirm-readiness. Tạo comment OPEN rồi yêu cầu bổ sung.
6. Citizen sửa form/giấy tờ và nộp lại đúng version. Version cũ phải 409;
   bộ checklist chứa null phải 400. Kiểm tra history, snapshot và diff.
7. Cán bộ nhận lại và xác nhận sẵn sàng khi không còn OPEN. Thử sửa checklist/upload/xóa/annotate
   sau xác nhận: phải bị chặn. Không còn API từ chối hồ sơ.
8. Xuất PDF từ submission đã lưu: kiểm tra nội dung thật và không lộ Word comment.
   Khi Gotenberg không dùng được phải trả lỗi, không trả PDF giả. Kiểm tra tài khoản
   citizen đồng thời có role Front Desk vẫn đọc được tài liệu hồ sơ mình nộp.
9. Kết nối SignalR, thực hiện thay đổi trạng thái và kiểm tra thông báo đúng người/phường.
   Ngắt/kết nối lại rồi tải REST danh sách để kiểm tra không mất dữ liệu. Kiểm tra
   inbox/outbox/delivery khi RabbitMQ bị gián đoạn trên môi trường thử riêng.

Kết quả kiểm tra tạm bằng handler/HTTP giả lập không thay thế các bước Docker trên.
Chưa xác nhận khóa nguyên tử request sửa file đang chạy đồng thời với quyết định duyệt
giữa hai service; không đánh dấu kiểm thử cạnh tranh phân tán là đã đạt.

Cập nhật ngày **07/10/2026**. Tài liệu chia theo **Service → Nhóm chức năng → Từng API**, mô tả các
API nghiệp vụ hiện có, các endpoint hệ thống và đường dẫn Gateway. Không phải xác nhận tình trạng deploy.

**Cách đọc:** Mỗi API có mục đích, quyền, cách dùng, kết quả và lỗi thường gặp trên các dòng riêng. Public
nghĩa là không cần đăng nhập. Bearer là access token lấy sau đăng nhập. Thay `{id}` bằng ID thật từ API danh
sách, không thay bằng tên người hay tên thủ tục.

**Lỗi chung:** API có bảo vệ trả 401 khi token không hợp lệ (refresh hoặc đăng nhập lại), 403 khi thiếu quyền
(kiểm tra/cấp đúng quyền). 200/201 là thành công, 202 là đã nhận để xử lý, 204 là thành công không có JSON
body. Các mục lỗi tập trung tình huống riêng của từng API, không liệt kê mọi lỗi hạ tầng có thể xảy ra.

**Tra cứu:** 1. IAM · 2. Procedure Catalog · 3. Document & Form · 4. AIOCR · 5. Gateway và hệ thống. Phần
**Phụ lục kỹ thuật** cuối file giữ các cổng, DTO, ví dụ JSON/fetch và cấu hình cần thiết. Các dẫn chiếu “mục
3.1/4.3/6.1” trong hướng dẫn là mục thuộc phụ lục.

## 1. IAM Service (Identity & Access Management)

**Chịu trách nhiệm:** Đăng ký, đăng nhập, quản lý phiên, hồ sơ cá nhân, khóa/mở tài khoản và phân quyền RBAC.

### Nhóm 1.1 — Xác thực & Quản lý phiên (`/api/v1/auth`)

Yêu cầu chung: cả bốn POST đều cần `X-CSRF-Protection: 1`. FE dùng `credentials: "include"` cho cookie đăng
nhập/refresh/đăng xuất. Role mặc định khi đăng ký là **REGISTERED_CITIZEN**. Thời hạn token lấy từ
response/cấu hình, không hardcode số phút/ngày vào FE.

#### API 01 — Đăng ký tài khoản công dân

`POST /api/v1/auth/register`

**Quyền / Header:** Public + CSRF

**Mục đích:** Tạo tài khoản mới cho người chưa có tài khoản, đồng thời tạo hồ sơ tên người dùng và gán vai trò
công dân. Không dùng API này để tự tạo tài khoản quản trị.

**Cách dùng:** Không cần đăng nhập. Gửi `username`, `email`, `password`, `fullName` và header
`X-CSRF-Protection: 1`. Ví dụ người dùng điền bốn ô trên màn hình Đăng ký rồi bấm gửi.

**Kết quả:** Nhận 201 và thông tin tài khoản vừa tạo. Sau đó gọi API 02 để đăng nhập; đăng ký chưa cấp phiên
đăng nhập.

**Trường hợp sai và cách xử lý:**

- Thiếu tên, email sai hoặc mật khẩu không đủ 8 ký tự/chữ hoa/ký tự đặc biệt → 400, sửa trường được báo.
- Trùng username/email → 409, dùng thông tin khác hoặc đăng nhập tài khoản đã có.
- Thiếu header CSRF hoặc Origin không được phép → 403, sửa cách gọi/cấu hình, không phải đổi mật khẩu.

#### API 02 — Đăng nhập

`POST /api/v1/auth/login`

**Quyền / Header:** Public + CSRF

**Mục đích:** Mở phiên làm việc để sử dụng các chức năng cần quyền.

**Cách dùng:** Gửi `usernameOrEmail` và `password`, kèm `X-CSRF-Protection: 1`. FE phải bật
`credentials: 'include'` để trình duyệt nhận cookie. Không cần Bearer trước khi đăng nhập.

**Kết quả:** Nhận 200, accessToken và thời gian hết hạn. Trình duyệt giữ refresh token trong cookie HttpOnly;
FE dùng accessToken cho các API cần đăng nhập.

**Trường hợp sai và cách xử lý:**

- Sai thông tin hoặc tài khoản không còn khả dụng → 401; kiểm tra thông tin/tình trạng tài khoản.
- 403 CSRF → kiểm tra header/Origin.
- Không thấy refreshToken trong JSON là bình thường; không cố đọc cookie HttpOnly bằng JavaScript.
- **Từ 10/11/2026 (IAM-01a):** sai mật khẩu 10 lần trong 15 phút cho cùng một tài khoản (đăng nhập bằng username
  hay email đều tính chung) → 429 `iam.login_locked`, `title` cho biết số phút phải chờ; trong thời gian này nhập
  đúng mật khẩu cũng bị từ chối. Cách xử lý: hiển thị `title`, gợi ý "Quên mật khẩu" — đổi mật khẩu bằng OTP gỡ
  khóa ngay. Đăng nhập đúng trước khi chạm ngưỡng thì bộ đếm về 0.
- Một địa chỉ IP gửi quá 30 yêu cầu đăng nhập/phút → 429 `iam.login_rate_limited`, header `Retry-After: 60`;
  đợi một phút rồi thử lại. FE không tự gửi lại liên tục khi gặp 429.

#### API 03 — Gia hạn phiên đăng nhập

`POST /api/v1/auth/refresh-token`

**Quyền / Header:** Public + Cookie + CSRF

**Mục đích:** Lấy access token mới khi access token cũ hết hạn mà người dùng chưa cần nhập lại mật khẩu.

**Cách dùng:** Gọi từ cùng host đã đăng nhập, gửi cookie bằng `credentials: 'include'` và header CSRF. **Không
gửi body AccessToken/RefreshToken**. FE chỉ cho một yêu cầu refresh chạy tại một thời điểm.

**Kết quả:** Nhận 200 với access token mới; cookie refresh cũ được thay bằng cookie mới. Dùng token mới để thử
lại yêu cầu trước đó một lần.

**Trường hợp sai và cách xử lý:**

- Không có cookie, cookie hết hạn, đã dùng hoặc bị thu hồi → 401, yêu cầu đăng nhập lại.
- Đăng nhập localhost rồi refresh bằng 127.0.0.1 có thể mất cookie; dùng nhất quán một hostname.
- Gửi nhiều lần đồng thời có thể làm một lần thất bại vì token chỉ được dùng một lần.

#### API 04 — Đăng xuất phiên hiện tại

`POST /api/v1/auth/revoke-token`

**Quyền / Header:** Bearer + Cookie + CSRF

**Mục đích:** Hủy khả năng gia hạn của phiên đang sử dụng khi người dùng bấm Đăng xuất.

**Cách dùng:** Gửi Bearer, header CSRF và cookie; không body. Sau khi xử lý, FE xóa access token đang giữ và
đưa người dùng về màn hình đăng nhập.

**Kết quả:** Nhận 204, cookie được xóa. Không có cookie refresh vẫn có thể nhận 204; không cần xem đây là lỗi.

**Trường hợp sai và cách xử lý:**

- Access token không hợp lệ → 401; thiếu header/Origin sai → 403.
- Chỉ xóa token trên FE mà không gọi API sẽ không thu hồi refresh trên server.
- API này không phải nút đăng xuất mọi thiết bị và không đảm bảo access token đã phát hành lập tức mất hiệu
  lực tại mọi service.


### Nhóm 1.2 — Người dùng & Hồ sơ cá nhân (`/api/v1/users`)

Hồ sơ gồm họ tên, số định danh, điện thoại, ngày sinh, giới tính, địa chỉ thường trú và tạm trú. Đăng ký đã
tạo hồ sơ; sửa bằng PUT, không POST lại. Xóa hồ sơ không xóa tài khoản.

#### API 05 — Xem tôi là ai và có quyền gì

`GET /api/v1/users/me`

**Quyền / Header:** Bearer + `iam.profile.read`

**Mục đích:** Hiển thị người đang đăng nhập, hồ sơ, vai trò và quyền; FE dùng để dựng menu phù hợp.

**Cách dùng:** Gửi Bearer của chính người dùng có `iam.profile.read`, không cần userId hay body.

**Kết quả:** Nhận 200 với tài khoản, profile nếu có, danh sách roles/permissions.

**Trường hợp sai và cách xử lý:**

- Dùng token người khác sẽ nhận thông tin của người đó, không phải người đang hiện trên giao diện.
- Token sai → 401; thiếu quyền → 403.
- Profile không có sau khi xóa hồ sơ không đồng nghĩa tài khoản đã bị xóa.

#### API 06 — Xem hồ sơ của mình

`GET /api/v1/users/me/profile`

**Quyền / Header:** Bearer + `iam.profile.read`

**Mục đích:** Điền dữ liệu hiện tại vào màn hình Hồ sơ cá nhân.

**Cách dùng:** Gửi Bearer có `iam.profile.read`, không body; hệ thống tự nhận biết người dùng từ token.

**Kết quả:** Nhận 200 với dữ liệu hồ sơ, không phải toàn bộ thông tin vai trò như API 05.

**Trường hợp sai và cách xử lý:**

- 404 nghĩa là chưa có/đã xóa hồ sơ — chuyển sang tạo hồ sơ bằng API 07.
- Không gọi lại GET mãi để chờ dữ liệu tự xuất hiện.

#### API 07 — Tạo lại hồ sơ của mình khi chưa có

`POST /api/v1/users/me/profile`

**Quyền / Header:** Bearer + `iam.profile.write`

**Mục đích:** Tạo hồ sơ cho tài khoản hiện chưa có hồ sơ.

**Cách dùng:** Gửi Bearer có `iam.profile.write` và các trường hồ sơ; fullName bắt buộc.

**Kết quả:** Nhận 201 và hồ sơ mới.

**Trường hợp sai và cách xử lý:**

- Sau đăng ký đã có hồ sơ, gọi POST sẽ nhận 409; muốn sửa thì dùng API 08.
- Dữ liệu sai như ngày sinh tương lai → 400.
- Số định danh trùng người khác → xung đột; kiểm tra lại, không đổi ngẫu nhiên để vượt kiểm tra.

#### API 08 — Sửa hồ sơ của mình

`PUT /api/v1/users/me/profile`

**Quyền / Header:** Bearer + `iam.profile.write`

**Mục đích:** Lưu thông tin cá nhân sau khi chỉnh sửa.

**Cách dùng:** Có `iam.profile.write`; lấy hồ sơ bằng API 06, chỉnh rồi gửi toàn bộ trường muốn giữ lại.

**Kết quả:** Nhận 200 với hồ sơ đã cập nhật.

**Trường hợp sai và cách xử lý:**

- Chỉ gửi tên và bỏ địa chỉ có thể làm địa chỉ cũ bị xóa về null: đây là thay cả hồ sơ, không phải chỉ sửa các
  trường gửi lên.
- 404 → tạo hồ sơ trước; 400 → sửa trường sai; 409 → kiểm tra trùng số định danh hoặc tải lại nếu hồ sơ đã
  thay đổi.

#### API 09 — Xóa hồ sơ của mình

`DELETE /api/v1/users/me/profile`

**Quyền / Header:** Bearer + `iam.profile.write`

**Mục đích:** Gỡ thông tin hồ sơ cá nhân, không xóa tài khoản đăng nhập.

**Cách dùng:** Có `iam.profile.write`, gọi không body sau khi người dùng chọn xóa.

**Kết quả:** Nhận 204; lần xem hồ sơ sau có thể trả 404. Có thể tạo lại bằng API 07.

**Trường hợp sai và cách xử lý:**

- Dùng API này với ý định khóa/xóa tài khoản sẽ không đạt mục đích.
- Nếu hồ sơ không còn tồn tại, xử lý phản hồi không tìm thấy thay vì thông báo hệ thống hỏng.


### Nhóm 1.3 — Quản trị tài khoản & Hồ sơ người dùng

Dùng cho IT_ADMIN có iam.manage hoặc MANAGER đã được gán phường. Tài khoản quản lý việc đăng nhập; hồ sơ quản lý thông tin cá nhân. Chọn
đúng userId trước khi thao tác.

#### API 14 — Danh sách tài khoản

`GET /api/v1/accounts`

**Quyền / Header:** Bearer: Admin toàn hệ thống / Manager trong phường

**Mục đích:** Quản trị tìm tài khoản để xem trạng thái, sửa hồ sơ hoặc cấp vai trò.

**Cách dùng:** Trong phạm vi quản lý; gọi `?page=1&pageSize=20`. Dùng id trong từng dòng cho các API tài khoản/hồ
sơ/RBAC.

**Kết quả:** Nhận 200 gồm items và tổng số tài khoản `total`.

**Trường hợp sai và cách xử lý:**

- pageSize vượt 100 hoặc trang không hợp lệ → 400.
- Trang rỗng không có nghĩa toàn hệ thống không có tài khoản; kiểm tra page và total.
- API này chưa có tham số tìm theo tên được công bố.

#### API 15 — Xem một tài khoản

`GET /api/v1/accounts/{userId}`

**Quyền / Header:** Bearer: Admin toàn hệ thống / Manager trong phường

**Mục đích:** Xem username, email, trạng thái hoạt động và ngày tạo trước khi quản trị thao tác.

**Cách dùng:** Trong phạm vi quản lý, điền id lấy từ API 14; không body.

**Kết quả:** Nhận 200 với thông tin tài khoản.

**Trường hợp sai và cách xử lý:**

- userId không tồn tại → 404, tải lại danh sách.
- Không tìm họ tên/địa chỉ trong response này; dùng API 10 để xem hồ sơ.

#### API 16 — Khóa hoặc mở lại tài khoản

`PUT /api/v1/accounts/{userId}/status`

**Quyền / Header:** Bearer: Admin toàn hệ thống / Manager trong phường

**Mục đích:** Ngừng cho một tài khoản sử dụng hệ thống hoặc cho phép hoạt động trở lại.

**Cách dùng:** Trong phạm vi quản lý; gửi `{ "isActive": false }` để khóa, true để mở. Không có trường thời hạn
khóa tự động.

**Kết quả:** Nhận 204. Khi khóa, refresh token bị thu hồi; khi mở lại, người dùng đăng nhập lại để có phiên
mới.

**Trường hợp sai và cách xử lý:**

- Bỏ isActive → 400; tài khoản không có → 404; tự khóa mình hoặc khóa IT_ADMIN hoạt động cuối cùng → 409.
- Không dùng thao tác này thay cho xóa hồ sơ; và không khẳng định JWT đã cấp mất hiệu lực ngay ở mọi service
  chỉ kiểm tra JWT.

#### API 60 — Danh sách hồ sơ người dùng

**Method & Đường dẫn:** `GET /api/v1/users/profiles?page=1&pageSize=20`

**Mục đích:** Hiển thị danh sách thông tin cá nhân để quản lý mở/xem/sửa hồ sơ theo userId.
Khác danh sách tài khoản, API này chỉ trả hồ sơ đang tồn tại; người chưa có/đã xóa profile không xuất hiện.

**Ai sử dụng:** IT_ADMIN có quyền iam.manage xem toàn hệ thống. Manager đã được gán phường chỉ xem
Front Desk cùng phường theo phạm vi quản lý hiện hành; không xem công dân hoặc cán bộ phường khác.
Front Desk có role đặc quyền khác ngoài FRONT_DESK_OFFICER/REGISTERED_CITIZEN không thuộc phạm vi Manager.

**Cách gọi:** Gửi `Authorization: Bearer <accessToken>`, không body. page mặc định 1 (tối đa 1.000.000),
pageSize mặc định 20 (tối đa 100). Muốn lấy hết thì gọi lần lượt các trang đến khi đủ total.
Không truyền wardId/userId để tự mở rộng quyền. Gateway dùng cùng route tại cổng 5000; IAM local cổng 5001.

**Kết quả:** 200 với `{items, page, pageSize, total}`, sắp xếp fullName rồi userId để phân trang ổn định.
Mỗi item gồm userId, fullName, identityNumber, phoneNumber, dateOfBirth, gender, permanentAddress,
temporaryAddress, updatedAt. Trường null bị bỏ theo cấu hình JSON của IAM. updatedAt là UTC.
Lấy userId để gọi `GET /api/v1/users/{userId}/profile`; không nhầm profile với tài khoản đăng nhập.
Hồ sơ tài khoản bị khóa vẫn xuất hiện nếu thuộc phạm vi; total là số profile được phép xem, không phải số user.

**Lỗi và cách xử lý:**

- 400 khi page/pageSize sai hoặc không phải số → sửa query theo errors tiếng Việt.
- 401 khi token sai/hết hạn → refresh qua IAM hoặc đăng nhập lại.
- 403 khi không có quyền, Manager chưa có phường hoặc tài khoản quản lý bị khóa → nhờ Admin kiểm tra.
- items rỗng vẫn trả 200; kiểm tra trang và hồ sơ trong phạm vi, không xem đây là lỗi hệ thống.

#### API 10 — Quản trị xem hồ sơ một người

`GET /api/v1/users/{userId}/profile`

**Quyền / Header:** Bearer: Admin toàn hệ thống / Manager trong phường

**Mục đích:** Người quản lý xem hồ sơ tài khoản được chọn trong màn hình quản trị.

**Cách dùng:** Lấy userId từ danh sách tài khoản API 14, điền vào URL và gửi Bearer quản trị.

**Kết quả:** Nhận 200 với hồ sơ của đúng userId đã chọn.

**Trường hợp sai và cách xử lý:**

- Nhập username thay UUID không gọi được route hợp lệ.
- 404 → kiểm tra tài khoản hoặc hồ sơ có tồn tại; không tự coi đó là lỗi đăng nhập.

#### API 11 — Quản trị tạo hồ sơ cho một người

`POST /api/v1/users/{userId}/profile`

**Quyền / Header:** Bearer: Admin toàn hệ thống / Manager trong phường

**Mục đích:** Bổ sung hồ sơ còn thiếu cho một tài khoản đã tồn tại; không tạo tài khoản mới.

**Cách dùng:** Trong phạm vi quản lý, chọn đúng userId và gửi dữ liệu hồ sơ có fullName.

**Kết quả:** Nhận 201 với hồ sơ được tạo cho người đó.

**Trường hợp sai và cách xử lý:**

- userId không có → 404; đã có hồ sơ → 409, dùng API 12; dữ liệu sai → 400.
- Kiểm tra người được chọn để tránh tạo thông tin cho nhầm tài khoản.

#### API 12 — Quản trị sửa hồ sơ một người

`PUT /api/v1/users/{userId}/profile`

**Quyền / Header:** Bearer: Admin toàn hệ thống / Manager trong phường

**Mục đích:** Sửa thông tin hồ sơ cho tài khoản được quản trị chọn.

**Cách dùng:** Trong phạm vi quản lý; đọc bằng API 10 trước rồi gửi đầy đủ hồ sơ đã chỉnh.

**Kết quả:** Nhận 200 với dữ liệu mới.

**Trường hợp sai và cách xử lý:**

- Bỏ trường tùy chọn sẽ xóa giá trị cũ; không dùng PUT như thao tác sửa riêng một ô.
- 404 → kiểm tra user/hồ sơ; 400/409 → xem lỗi trường hoặc trùng số định danh và sửa lại.

#### API 13 — Quản trị xóa hồ sơ một người

`DELETE /api/v1/users/{userId}/profile`

**Quyền / Header:** Bearer: Admin toàn hệ thống / Manager trong phường

**Mục đích:** Xóa hồ sơ được chọn trong quản trị, giữ lại tài khoản.

**Cách dùng:** Trong phạm vi quản lý, kiểm tra userId rồi gọi không body.

**Kết quả:** Nhận 204; tài khoản không bị khóa bởi thao tác này.

**Trường hợp sai và cách xử lý:**

- Chọn nhầm userId sẽ tác động nhầm hồ sơ; cần xác nhận đúng người trên giao diện.
- Muốn ngăn người đó đăng nhập thì dùng API 16, không dùng xóa hồ sơ.



**Phạm vi bắt buộc:** Manager chỉ thấy/quản lý Front Desk cùng phường công tác, không phải
địa chỉ thường trú. Backend lấy phường từ database. Không có phường thì 403; user ngoài phạm
vi trả 404 ở API tài khoản/hồ sơ. Front Desk kiêm role quản trị/role tùy chỉnh được bảo vệ,
Manager không quản lý tài khoản đó. Admin quản lý toàn bộ, kể cả tài khoản chưa gán phường.

### Nhóm 1.3b — Danh sách người dùng, phường và tạo Front Desk

Admin là IT_ADMIN có iam.manage. Manager cần role MANAGER đang hoạt động và phường công tác
được Admin gán. Một phường có nhiều Front Desk. Không cấp iam.manage toàn cục cho Manager.

#### API 54 — Danh sách người dùng và thông tin hồ sơ

`GET /api/v1/users`

**Quyền:** Admin xem tất cả; Manager chỉ xem Front Desk cùng phường.

**Mục đích:** Dựng màn hình quản lý nhân sự có tài khoản, hồ sơ, phường và vai trò.
API accounts là bản gọn về tài khoản; API users này có thêm thông tin người dùng.

**Cách dùng:** Gọi `?page=1&pageSize=20`, pageSize từ 1 đến 100. Backend tự giới hạn phạm vi;
không nhận wardId để Manager tùy ý chọn xem phường khác. Gọi nhiều trang để lấy toàn bộ
người dùng trong phạm vi, không tải không giới hạn một lần.

**Kết quả:** 200 `{items,page,pageSize,total}`. Mỗi item gồm id, username, email, isActive,
wardId?, wardName?, profile? (cấu trúc hồ sơ ở mục 3.1), roles là mảng `{id,roleName}`.
Không trả passwordHash hoặc refresh token. total cũng chỉ tính trong phạm vi được phép.

**Trường hợp sai:** Phân trang sai → 400; thiếu quyền/chưa gán phường → 403.
Danh sách rỗng có thể do phường chưa có Front Desk. roles của API này là object có ID;
roles trong GET users/me vẫn là mảng tên. Dùng role ID từ dữ liệu, không đoán ID theo thứ tự.

#### API 55 — Tạo tài khoản Front Desk

`POST /api/v1/accounts/front-desk`

**Quyền:** Admin hoặc Manager trong phường.

**Mục đích:** Tạo tài khoản đăng nhập, hồ sơ và role FRONT_DESK_OFFICER trong một giao dịch.
Manager không phải đăng ký tài khoản công dân rồi nhờ Admin nâng quyền cho từng cán bộ.

**Cách dùng:** Gửi username, email, password, fullName, wardId?. Manager bỏ wardId để server
tự lấy phường của mình; Admin phải chọn wardId hợp lệ. Quy tắc mật khẩu giống đăng ký:
ít nhất 8 ký tự, có chữ hoa và ký tự đặc biệt, tối đa 72 byte UTF-8.

**Kết quả:** 201 ManagedUserDto giống một item của API 54, Location tới accounts/{id}.
Tài khoản mới active, có hồ sơ và role Front Desk; không tự đăng nhập hoặc trả token.

**Trường hợp sai:** Dữ liệu sai → 400; username/email trùng → 409; Manager truyền phường
khác → 403; Admin không chọn phường hoặc phường không tồn tại → 404. Không có trường cho
Manager tùy ý chọn role quản trị trong body. Không ghi mật khẩu thực vào tài liệu/mã FE.

#### API 56 — Xem danh sách phường công tác

`GET /api/v1/accounts/wards`

**Quyền:** Admin hoặc Manager đã có phường.

**Mục đích:** Lấy ID phường cho màn hình tạo cán bộ/gán phường.

**Cách dùng:** Gửi Bearer, không body. Admin nhận toàn bộ phường; Manager chỉ nhận phường mình.

**Kết quả:** 200 mảng `{id,code,name,status,statusChangedAtUtc}` gồm cả phường đã ngừng (từ 23/12/2026). Lọc tùy chọn `?status=ACTIVE,NOT_ACCEPTING`; giá trị lạ → `400 ward.invalid_status_filter`. Đây là phường công tác, không suy ra từ địa chỉ hồ sơ.

**Trường hợp sai:** 403 nếu Manager chưa có phường. Admin nhận mảng rỗng thì tạo phường trước.

#### API 57 — Admin tạo phường

`POST /api/v1/accounts/wards`

**Quyền:** Chỉ Admin.

**Mục đích:** Khởi tạo đơn vị quản lý để gán Manager và Front Desk.

**Cách dùng:** Gửi ví dụ `{ "code": "DEMO_A", "name": "Phường minh họa A" }`.
Code tối đa 50, chỉ chữ ASCII/số/gạch ngang/gạch dưới, chuẩn hóa chữ hoa; name tối đa 255.

**Kết quả:** 201 `{id,code,name,status,statusChangedAtUtc}`, `status` là `ACTIVE`. Giữ ID để gán tài khoản ở API 58.

**Trường hợp sai:** Thiếu/sai trường → 400; mã trùng → 409; Manager gọi → 403.
Tạo phường không tự tạo tài khoản Manager.

#### API 58 — Admin gán hoặc chuyển phường công tác

`PUT /api/v1/accounts/{userId}/ward`

**Quyền:** Chỉ Admin. Manager không tự chuyển phường hoặc đưa người ngoài vào phường mình.

**Mục đích:** Xác lập phạm vi quản lý bằng quan hệ dữ liệu cụ thể.

**Cách dùng:** Gửi `{ "wardId": "<UUID từ API 56>" }`. Gửi wardId null để gỡ phường.
Body rỗng `{}` cũng có wardId null, vì vậy FE phải gửi rõ lựa chọn trước khi lưu.

**Kết quả:** 204, cập nhật phường và thu hồi refresh token của tài khoản được chuyển.
Phạm vi IAM được kiểm tra lại từ DB ngay cả với access token cũ; user/me trả wardId mới.

**Trường hợp sai:** User/phường không có → 404; Manager gọi → 403. Phường INACTIVE → `409 ward.inactive` (NOT_ACCEPTING vẫn gán được). Gỡ phường khỏi Manager
khiến Manager mất quyền quản lý cán bộ cho đến khi được gán lại. Không tự chuyển toàn bộ
Front Desk theo khi chuyển Manager; Admin phải xử lý từng tài khoản cần chuyển.

**Luồng sử dụng:** Admin tạo phường → gán role MANAGER bằng RBAC và gán wardId cho Manager
→ Manager tạo Front Desk (tự thuộc phường mình) → GET users/accounts để quản lý.
Manager có thể PUT/DELETE role FRONT_DESK_OFFICER của người cùng phường theo API 27/28;
không được cấp role khác. Catalog chỉ dùng lọc, không gắn cứng vào tài khoản.

### Nhóm 1.4 — Phân quyền vai trò RBAC (`/api/v1/rbac`)

RBAC Admin: tài khoản đang hoạt động có **IT_ADMIN và iam.manage**. Vai trò là nhóm người dùng; quyền là hành
động được phép. Tạo role mới không tự bổ sung chức năng backend hay vượt các policy cố định.

#### API 17 — Danh sách vai trò

`GET /api/v1/rbac/roles`

**Quyền / Header:** RBAC Admin

**Mục đích:** Hiển thị các vai trò để quản trị chọn khi cấp quyền.

**Cách dùng:** Gọi `?page=1&pageSize=20`, gửi Bearer quản trị.

**Kết quả:** Nhận 200 với danh sách role và tổng số. Giữ id, không dùng thứ tự dòng làm roleId.

**Trường hợp sai và cách xử lý:**

- Phân trang sai → 400; trang rỗng → kiểm tra trang/tổng.
- Không tự mặc định IT_ADMIN luôn là một số ID cố định trên mọi môi trường.

#### API 18 — Xem chi tiết vai trò

`GET /api/v1/rbac/roles/{roleId}`

**Quyền / Header:** RBAC Admin

**Mục đích:** Xem tên, mô tả, có phải vai trò hệ thống không và các quyền đang được gán.

**Cách dùng:** Điền roleId từ API 17, không body.

**Kết quả:** Nhận 200 với thông tin vai trò.

**Trường hợp sai và cách xử lý:**

- Không tồn tại → 404; truyền tên role thay số không đúng route. isSystem=true là dấu hiệu vai trò được bảo
  vệ, không phải được phép xóa.

#### API 19 — Tạo vai trò tùy chỉnh

`POST /api/v1/rbac/roles`

**Quyền / Header:** RBAC Admin

**Mục đích:** Tạo nhóm quyền mới khi hệ thống cần thêm nhóm người dùng.

**Cách dùng:** Gửi ví dụ `{ "roleName": "CUSTOM_OFFICER", "description": "Nhóm cán bộ bổ sung" }`, sau đó
dùng API 24 để gán quyền và API 27 để gán người.

**Kết quả:** Nhận 201 với vai trò mới. Chỉ tạo role không tự cấp nó cho ai và không tự thêm chức năng backend.

**Trường hợp sai và cách xử lý:**

- Tên có dấu/khoảng trắng, bắt đầu bằng số hoặc quá dài → 400; trùng tên → 409.
- Role tùy chỉnh không tự vượt policy cố định PROCEDURE_MANAGER/IT_ADMIN của Procedure.

#### API 20 — Sửa vai trò

`PUT /api/v1/rbac/roles/{roleId}`

**Quyền / Header:** RBAC Admin

**Mục đích:** Cập nhật tên/mô tả vai trò, không phải sửa danh sách quyền.

**Cách dùng:** Gửi roleName và description mới cho roleId đã chọn.

**Kết quả:** Nhận 200 với role đã sửa.

**Trường hợp sai và cách xử lý:**

- Role không có → 404; tên sai → 400; trùng tên hoặc đổi tên role hệ thống → 409.
- Muốn đổi quyền thì gọi API 24/25.
- Mô tả role hệ thống có thể chỉnh khi giữ nguyên tên được bảo vệ.

#### API 21 — Xóa vai trò tùy chỉnh

`DELETE /api/v1/rbac/roles/{roleId}`

**Quyền / Header:** RBAC Admin

**Mục đích:** Bỏ vai trò tùy chỉnh không còn dùng.

**Cách dùng:** Kiểm tra role không phải hệ thống và không còn được gán cho người dùng, rồi gọi không body.

**Kết quả:** Nhận 204; cập nhật lại danh sách role trên giao diện.

**Trường hợp sai và cách xử lý:**

- Role hệ thống hoặc còn người dùng được gán → 409; gỡ vai trò khỏi người dùng trước nếu thật sự cần xóa.
- Role không tồn tại → 404.
- Không xóa tài khoản người dùng để xử lý lỗi này.

#### API 22 — Xem danh sách quyền có sẵn

`GET /api/v1/rbac/permissions`

**Quyền / Header:** RBAC Admin

**Mục đích:** Lấy các quyền mà backend hiện biết để dựng danh sách chọn quyền.

**Cách dùng:** Gửi Bearer quản trị, không body, không cần roleId.

**Kết quả:** Nhận 200 với mã, tên, module và id của từng quyền.

**Trường hợp sai và cách xử lý:**

- Không thấy quyền mong muốn không có nghĩa gọi lỗi; quyền đó có thể chưa được triển khai/seed.
- Không tự gửi một permissionId đoán vào API gán quyền; lấy ID từ danh sách này.

#### API 23 — Xem quyền của một vai trò

`GET /api/v1/rbac/roles/{roleId}/permissions`

**Quyền / Header:** RBAC Admin

**Mục đích:** Đánh dấu các quyền role đang có trong màn hình phân quyền.

**Cách dùng:** Chọn role từ API 17, gọi với roleId, không body.

**Kết quả:** Nhận 200 với mảng quyền; mảng rỗng nghĩa role chưa có quyền.

**Trường hợp sai và cách xử lý:**

- Role không còn tồn tại → 404, tải lại danh sách.
- Không coi mảng rỗng là lý do cấp tất cả quyền tự động.

#### API 24 — Gán một quyền cho vai trò

`PUT /api/v1/rbac/roles/{roleId}/permissions/{permissionId}`

**Quyền / Header:** RBAC Admin

**Mục đích:** Cho người thuộc vai trò được hưởng thêm một quyền của IAM.

**Cách dùng:** Lấy roleId từ API 17, permissionId từ API 22; điền cả hai trong URL, không body.

**Kết quả:** Nhận 204; tải lại API 23 để thấy quyền vừa gán. Gán lại liên kết đã có không tạo quyền trùng.

**Trường hợp sai và cách xử lý:**

- Role/quyền không có → 404.
- Gán đúng quyền cho nhầm role vẫn có thể thành công và tác động nhiều người; kiểm tra tên role và quyền trước
  khi gửi.

#### API 25 — Gỡ một quyền khỏi vai trò

`DELETE /api/v1/rbac/roles/{roleId}/permissions/{permissionId}`

**Quyền / Header:** RBAC Admin

**Mục đích:** Ngừng cấp một quyền thông qua vai trò này; không xóa định nghĩa quyền.

**Cách dùng:** Chọn liên kết từ API 23, gọi không body.

**Kết quả:** Nhận 204. Người dùng còn role khác cấp cùng quyền thì vẫn có thể giữ quyền đó.

**Trường hợp sai và cách xử lý:**

- Không có role/quyền → 404; gỡ quyền quản trị hệ thống của IT_ADMIN → 409 vì được bảo vệ.
- Đừng kết luận gỡ thất bại chỉ vì một người vẫn còn quyền qua vai trò khác.

#### API 26 — Xem các vai trò của một tài khoản

`GET /api/v1/rbac/users/{userId}/roles`

**Quyền / Header:** RBAC Admin

**Mục đích:** Xem một người đang là công dân, cán bộ hay quản trị trước khi điều chỉnh.

**Cách dùng:** Lấy userId từ API 14 và gọi không body.

**Kết quả:** Nhận 200 với mảng role; một người có thể có nhiều role.

**Trường hợp sai và cách xử lý:**

- userId không tồn tại → 404.
- Không dùng email thay userId; không suy ra vai trò chỉ từ tên tài khoản.

#### API 27 — Gán vai trò cho tài khoản

`PUT /api/v1/rbac/users/{userId}/roles/{roleId}`

**Quyền / Header:** RBAC Admin hoặc Manager cấp/gỡ riêng FRONT_DESK_OFFICER cùng phường

**Mục đích:** Ví dụ cấp PROCEDURE_MANAGER cho người phụ trách thủ tục.

**Cách dùng:** Lấy hai ID từ API 14 và 17, gọi không body; sau đó người được cấp lấy token mới.

**Kết quả:** Nhận 204; API 26 có role vừa thêm. Không tự gỡ các role cũ.

**Từ 08/11/2026 (FE-REQ BE-C):** mỗi tài khoản chỉ có **một** vai trò. Nếu tài khoản đã có vai trò khác → 409 `iam.single_role_required`; dùng API 27b để đổi vai trò. Gán `IT_ADMIN` qua API này → 409 `iam.admin_role_protected`.

**Trường hợp sai và cách xử lý:**

- Người/role không tồn tại → 404.
- Đã cấp mà Procedure vẫn báo 403 có thể vì JWT cũ chưa chứa role mới; refresh hoặc đăng nhập lại.
- Đừng cấp IT_ADMIN chỉ để né lỗi thiếu role quản lý thủ tục.


Manager không được gán IT_ADMIN, MANAGER hoặc role khác. Chỉ cấp/gỡ FRONT_DESK_OFFICER
cho tài khoản cùng phường chưa có role đặc quyền; vượt phạm vi trả 403. Sau khi gỡ role,
người đó không còn xuất hiện trong danh sách Front Desk của Manager. Admin có thể đổi
phường; Manager không tự chuyển người sang phường mình.

#### API 27b — Đổi vai trò của tài khoản (thay vai trò duy nhất)

`PUT /api/v1/rbac/users/{userId}/role` — body `{"roleId": 3}`

**Quyền / Header:** như API 27: RBAC Admin, hoặc Manager chỉ đổi sang FRONT_DESK_OFFICER cho tài khoản cùng phường.

**Mục đích:** Ví dụ chuyển một cán bộ từ FRONT_DESK_OFFICER sang MANAGER, hoặc chuyển công dân thành cán bộ, trong **một** lệnh.

**Cách dùng:** Lấy `userId` và `roleId` (API 14), gọi PUT với body. BE thu hồi mọi vai trò cũ và gán vai trò mới trong cùng giao dịch, ghi audit `role.replaced` kèm danh sách vai trò cũ và vai trò mới. Người được đổi phải lấy token mới (refresh hoặc đăng nhập lại).

**Kết quả:** 200 RoleDto của vai trò mới. Đã đúng vai trò đó → 200, không đổi gì.

**Trường hợp sai và cách xử lý:**

- 409 `iam.admin_role_protected`: không đổi sang IT_ADMIN qua luồng nhân sự. Tài khoản IT_ADMIN mới chỉ tạo bằng thao tác vận hành (SQL/seed) do chủ dự án duyệt.
- 409 `iam.self_role_change`: không tự đổi vai trò của chính mình.
- 409 `iam.last_admin`: không đổi IT_ADMIN cuối cùng đang hoạt động sang vai trò khác.
- 403: Manager đổi sang vai trò khác FRONT_DESK_OFFICER hoặc ngoài phường; 404: người/vai trò không tồn tại; 400: `roleId` ≤ 0.

#### API 28 — Gỡ vai trò khỏi tài khoản

`DELETE /api/v1/rbac/users/{userId}/roles/{roleId}`

**Quyền / Header:** RBAC Admin hoặc Manager cấp/gỡ riêng FRONT_DESK_OFFICER cùng phường

**Mục đích:** Thu lại nhóm quyền người đó không còn được giao.

**Cách dùng:** Xem API 26, chọn đúng role cần gỡ, gọi không body.

**Kết quả:** Nhận 204; các role khác của người dùng vẫn giữ nguyên.

**Trường hợp sai và cách xử lý:**

- Người/role không tồn tại → 404; gỡ IT_ADMIN hoạt động cuối cùng → 409.
- Service chỉ đọc JWT có thể còn nhận role trong token cũ đến khi token hết hạn; không coi thay đổi DB là bảo
  đảm thu hồi tức thì ở mọi nơi.


Manager không được gán IT_ADMIN, MANAGER hoặc role khác. Chỉ cấp/gỡ FRONT_DESK_OFFICER
cho tài khoản cùng phường chưa có role đặc quyền; vượt phạm vi trả 403. Sau khi gỡ role,
người đó không còn xuất hiện trong danh sách Front Desk của Manager. Admin có thể đổi
phường; Manager không tự chuyển người sang phường mình.

#### API 29 — Xem nhật ký phân quyền

`GET /api/v1/rbac/audit-logs`

**Quyền / Header:** RBAC Admin

**Mục đích:** Tra cứu ai đã thao tác gì lên role/quyền/tài khoản trong luồng RBAC.

**Cách dùng:** Gọi `?page=1&pageSize=20`, mở từng dòng để xem actor, action, đối tượng và thời gian.

**Kết quả:** Nhận 200 với danh sách và tổng số; details là chuỗi JSON cần parse nếu muốn trình bày thành các
trường.

**Trường hợp sai và cách xử lý:**

- Phân trang không hợp lệ → 400.
- Đây không phải lịch sử mọi hành động trong toàn hệ thống, cũng không có thao tác sửa/xóa log được công bố.


## 2. Procedure Catalog Service (Danh mục & Quản lý thủ tục)

**Chịu trách nhiệm:** Tra cứu thủ tục cho công dân; quản lý nội dung, trạng thái và lịch sử; lưu PDF gốc, bản
nháp đối soát và xuất bản.

### Nhóm 2.1 — Cổng công khai cho Công dân (`/api/v1/procedures`)

Không cần token. Chỉ trả thủ tục đang hoạt động (`isActive=true`); cờ này không thay thế việc xác minh hiệu
lực pháp lý của nội dung.

#### API 30 — Công dân tìm và xem danh sách thủ tục

`GET /api/v1/procedures`

**Quyền / Header:** Public

**Mục đích:** Hiển thị danh sách trên cổng công dân và tìm theo mã/tên/lĩnh vực/cấp thực hiện.

**Cách dùng:** Ví dụ `?keyword=ket%20hon&pageNumber=1&pageSize=10`. Dùng id từ kết quả để mở chi tiết qua API
31.

**Kết quả:** Nhận 200 với danh sách gọn và thông tin phân trang. Chỉ trả thủ tục đang hoạt động; không trả
toàn bộ nội dung chi tiết.

**Trường hợp sai và cách xử lý:**

- pageSize trên 50 hoặc bộ lọc sai → 400.
- Truyền isActive=false cũng không xem được thủ tục đã tắt.
- Không thấy kết quả → thử bỏ bộ lọc/kiểm tra trang; không kết luận thủ tục đã bị xóa.

#### API 31 — Xem chi tiết thủ tục công khai

`GET /api/v1/procedures/{id}`

**Quyền / Header:** Public

**Mục đích:** Dựng trang chi tiết gồm các trường hợp, bước thực hiện, giấy tờ, biểu mẫu và căn cứ pháp lý.

**Cách dùng:** Lấy UUID từ API 30 rồi gọi; đây không phải route tra theo mã thủ tục dạng 1.116789.

**Kết quả:** Nhận 200 với đầy đủ dữ liệu để dựng trang. Mỗi case có thể có các bước và giấy tờ khác nhau.

**Trường hợp sai và cách xử lý:**

- Nhập mã thủ tục thay UUID không đúng route; thủ tục không có/đã tắt → 404.
- Không chỉ hiển thị case đầu tiên rồi bỏ những trường hợp còn lại.
- Link PDF riêng tư cần lấy qua API 32.

#### API 32 — Mở PDF gốc cho công dân

`GET /api/v1/procedures/{id}/source`

**Quyền / Header:** Public
**Mục đích:** Cho người xem đối chiếu trang thủ tục với văn bản PDF gốc đã lưu qua luồng draft, hoặc PDF gắn trực tiếp bằng API 32a (từ 09/11/2026).

**Cách dùng:** Gọi khi người dùng bấm Xem PDF, lấy `url` trong response rồi mở URL đó.

**Kết quả:** Nhận 200 với link tạm dùng trong 600 giây. Không phải response bytes PDF trực tiếp.

**Trường hợp sai và cách xử lý:**

- Thủ tục bị tắt hoặc không có draft Published khớp nguồn → 404; chỉ điền OriginalPdfUrl thủ công chưa đủ tạo
  liên kết này. Màn quản trị xem PDF của thủ tục đang ẩn phải dùng API 32b, không dùng API này.
- Blob chưa cấu hình → 503.

#### API 32a — Gắn PDF gốc cho thủ tục nhập tay (09/11/2026)

`POST /api/v1/procedure-manager/procedures/{id}/source` — `multipart/form-data`, trường `file`.

**Quyền / Header:** Bearer token, quyền `procedure.update` (Procedure Manager).

**Mục đích:** Thủ tục tạo bằng tay (không qua "PDF và bản nháp") không có PDF nên API 32 luôn trả 404 `draft.source_not_found`. API này tải PDF lên và gắn vào thủ tục; sau đó API 32 và nguồn PDF của phiên bản dùng được như thủ tục tạo từ bản nháp, để cán bộ mở PDF gốc khi xử lý hồ sơ.

**Cách dùng:** Ở trang chi tiết/sửa thủ tục, khi API 32 trả 404, hiện nút "Tải PDF gốc". Chọn file rồi gọi API này. Gắn lại lần nữa sẽ thay PDF hiện tại.

**Kết quả:** 200 trả `ProcedureDetailDto` mới với `originalPdfUrl`, `pdfFileName`. Hệ thống tạo một phiên bản lưu trạng thái trước khi gắn (Lịch sử phiên bản có thêm một dòng). Bản ghi PDF xuất hiện trong danh sách "PDF và bản nháp" với trạng thái `Published`.

**Trường hợp sai và cách xử lý:**

- 400 `draft.invalid_pdf`: không phải PDF, tên không có đuôi .pdf, tên quá 255 ký tự hoặc file quá 20 MB. Chọn lại file.
- 404 `procedure.not_found`: sai id thủ tục.
- 503 `draft.storage_not_configured`: máy chủ chưa cấu hình Blob; báo BE.
- 503 `draft.storage_unavailable` (từ 11/11/2026): lưu file lên Blob thất bại; thử lại sau, vẫn lỗi thì báo BE kèm traceId.
- Lỗi 500 trước 11/11/2026 khi gắn PDF (BE-I) do BE không nạp lĩnh vực của thủ tục khi trả kết quả; đã sửa.
- Từ 10/11/2026 (PROC-01c): PUT sửa thủ tục mà không gửi `originalPdfUrl` (bỏ trường hoặc `null`) thì BE **giữ** PDF đang gắn và `pdfFileName`. Trước bản sửa này PUT thiếu trường làm mất liên kết PDF. Muốn thay PDF thì gọi lại API 32a.
- Xem lại PDF vừa gắn khi thủ tục còn ẩn: dùng API 32b (API 32 chỉ phục vụ thủ tục đang công khai).

#### API 32b — Xem PDF gốc hiện tại ở màn quản trị (10/11/2026)

`GET /api/v1/procedure-manager/procedures/{id}/source`

**Quyền / Header:** Bearer token, quyền `procedure.source.read` (Procedure Manager, IT Admin).

**Mục đích:** Thủ tục tạo tay mặc định ẩn (`isActive=false`). API 32 công khai trả 404 với thủ tục ẩn, nên cán bộ không mở được PDF vừa gắn bằng API 32a để kiểm tra trước khi công khai. API này trả PDF gốc hiện tại kể cả khi thủ tục đang ẩn.

**Cách dùng:** Ở trang chi tiết/sửa thủ tục của màn quản trị, nút "Xem PDF" gọi API này, lấy `url` rồi mở. Cổng công dân vẫn dùng API 32.

**Kết quả:** 200 `{ "url": "...", "expiresInSeconds": 600 }` — link tạm 10 phút, không phải bytes PDF.

**Trường hợp sai và cách xử lý:**

- 404 `draft.source_not_found`: thủ tục chưa có PDF gắn qua hệ thống (chưa gọi API 32a hoặc không tạo từ bản nháp), hoặc `originalPdfUrl` đã bị đổi thành URL khác bằng PUT. Gắn lại bằng API 32a.
- 401/403: thiếu token hoặc thiếu quyền `procedure.source.read`.
- 503 `draft.storage_not_configured`: máy chủ chưa cấu hình Blob; báo BE.
- Link hết hạn → gọi lại API, không lưu link tạm.

**Tóm tắt lệ phí/thời hạn (từ 09/11/2026):** khi tạo/sửa thủ tục, `feeSummary` và `processingTimeSummary` được để trống nếu phần Thời hạn & lệ phí (`contentPayload.submissionMethods`) có ít nhất một cách nộp; BE tự sinh, ví dụ "Miễn phí", "10.000 VND", "10.000 – 20.000 VND", "7 ngày", "3 – 7 ngày", "Trong ngày". Gửi chuỗi khác rỗng thì BE giữ nguyên. Cả hai đều trống → 400 `validation.failed`. `contentPayload.results` (Kết quả giải quyết) không bắt buộc; FE nên bỏ dấu `*`.
- Link cũ hết hạn → gọi lại API, không lưu cố định link tạm vào DB/FE.


#### API 59 — Danh sách lĩnh vực thủ tục để chọn bộ lọc

`GET /api/v1/procedures/categories`

**Quyền:** Public; Front Desk cũng dùng API này, không cần role Procedure Manager.

**Mục đích:** Cung cấp các lĩnh vực như Hộ tịch, Đất đai để giao diện dựng ô lọc thủ tục.

**Cách dùng:** Gọi không body; lấy id rồi gọi GET procedures?categoryId={id}.
Cán bộ có thể đổi lĩnh vực đang xem; chưa phân công cứng một hay nhiều lĩnh vực cho tài khoản.

**Kết quả:** 200 mảng `{id,categoryName,description?}`, sắp theo tên rồi ID. Trả các danh mục
đã có, kể cả danh mục chưa có thủ tục active; không trả nội dung thủ tục hoặc dữ liệu nhân sự.

**Trường hợp sai:** Không gửi categoryName thay categoryId vào API lọc. Danh mục có thể tồn tại
nhưng danh sách public rỗng nếu không có thủ tục đang hoạt động. Mỗi lần lọc hiện nhận một
categoryId; không truyền danh sách `1,2` vào tham số số nguyên. Front Desk được tự chọn mọi
lĩnh vực, không đồng nghĩa có quyền sửa thủ tục; việc sửa vẫn theo policy ProcedureManager.

### Nhóm 2.2 — Quản lý thủ tục (`/api/v1/procedure-manager/procedures`)

Cần token có **PROCEDURE_MANAGER hoặc IT_ADMIN**. Role MANAGER đơn thuần không đáp ứng policy này. Version là
số nguyên 1, 2, 3…; reason khi đổi trạng thái là tùy chọn.

#### API 33 — Quản trị xem toàn bộ thủ tục

`GET /api/v1/procedure-manager/procedures`

**Quyền / Header:** Bearer: PROCEDURE_MANAGER / IT_ADMIN

**Mục đích:** Quản lý cả thủ tục đang mở và đã tắt, xem số version của mỗi thủ tục.

**Cách dùng:** Ví dụ `?isActive=false&pageNumber=1&pageSize=20` để xem thủ tục đã tắt; bỏ isActive để xem cả
hai.

**Kết quả:** Nhận 200 với trạng thái, số version và phân trang.

**Trường hợp sai và cách xử lý:**

- pageSize trên 100/bộ lọc sai → 400; dùng token công dân hoặc role MANAGER đơn thuần → 403.
- Dùng API public thay API này sẽ thiếu các thủ tục đã tắt.

#### API 34 — Tạo thủ tục mới bằng cách nhập dữ liệu

`POST /api/v1/procedure-manager/procedures`

**Quyền / Header:** Bearer: PROCEDURE_MANAGER / IT_ADMIN

**Mục đích:** Cán bộ tạo thủ tục mới khi đã có dữ liệu đầy đủ, không cần đi qua upload PDF.

**Cách dùng:** Gửi payload mục 4.3, chọn categoryId đã tồn tại và mã thủ tục chưa có. Từ 09/11/2026 có thêm trường `isActive` (boolean, mặc định `false`): không gửi hoặc gửi `false` → thủ tục được tạo ở trạng thái **ẩn**, người dân chưa thấy; gửi `true` → công khai ngay. Bật/tắt sau bằng `PATCH /api/v1/procedure-manager/procedures/{id}/status`.

**Kết quả:** Nhận 201 với version 1 và `isActive` đúng như đã gửi (mặc định `false`). Chỉ thủ tục `isActive = true` xuất hiện ở cổng công dân.

**Trường hợp sai và cách xử lý:**

- Trùng mã → 409; tên quá ngắn/thiếu dữ liệu/danh mục không tồn tại → lỗi validation/nghiệp vụ, sửa theo
  response.
- FE cũ không gửi `isActive` sẽ tạo thủ tục ẩn (thay đổi so với trước 09/11/2026). Ô "Tôi đã kiểm tra thông tin và xác nhận công khai" nên map vào `isActive`: tick → `true`, không tick → `false` (đổi câu hướng dẫn "Thủ tục sẽ được công khai khi lưu thành công").

#### API 35 — Sửa thủ tục và lưu lịch sử

`PUT /api/v1/procedure-manager/procedures/{id}`

**Quyền / Header:** Bearer: PROCEDURE_MANAGER / IT_ADMIN

**Mục đích:** Cập nhật thủ tục đã có, giữ lại trạng thái trước sửa để tra cứu lịch sử.

**Cách dùng:** Điền id; gửi toàn bộ dữ liệu mới theo mục 4.3 cùng decisionNumber/effectiveDate ở cấp ngoài
cùng.

**Kết quả:** Nhận 200 với thủ tục mới; snapshot trạng thái cũ được lưu trong version tiếp theo.

**Trường hợp sai và cách xử lý:**

- ID không có → 404; dữ liệu sai → 400; mã trùng/xung đột → 409.
- Không chỉ gửi một trường như PATCH.
- Ngày hiệu lực không tự hẹn giờ cập nhật; thay đổi được áp dụng khi lệnh thành công.

#### API 36b — Hủy xuất bản thủ tục chưa từng công khai (12/11/2026)

`POST /api/v1/procedure-manager/procedures/{id}/unpublish` — Bearer, quyền `procedure.publish`, không có body.

- **Mục đích:** gỡ thủ tục xuất bản nhầm khi người dân **chưa từng thấy**. Thủ tục bị xóa hẳn cùng lịch sử phiên bản; bản nháp PDF tạo ra nó quay về `NeedsReview` (sửa và xuất bản lại, hoặc xóa bản nháp được).
- **Điều kiện:** `isActive = false` **và** `firstPublishedAt = null`. Từ 12/11/2026 xuất bản bản nháp tạo thủ tục **ẩn** (`isActive=false`); công khai là bước riêng bằng API 36, lần công khai đầu gán `firstPublishedAt`. Thủ tục có trước 12/11/2026 đều coi như đã từng công khai.
- **Kết quả:** 200 `true`.
- **Lỗi:** 404 `procedure.not_found`; 409 `procedure.already_public` khi đang hoặc đã từng công khai — chỉ dùng API 36 để ẩn. 401/403 khi thiếu token/quyền.
- **FE:** chi tiết thủ tục trả thêm `firstPublishedAt` (null = chưa từng công khai). Chỉ hiện nút "Hủy xuất bản" khi `firstPublishedAt == null && !isActive`.

#### API 36 — Mở hoặc ngừng hiển thị/tiếp nhận thủ tục

`PATCH /api/v1/procedure-manager/procedures/{id}/status`

**Quyền / Header:** Bearer: PROCEDURE_MANAGER / IT_ADMIN

**Mục đích:** Đánh dấu thủ tục đang được sử dụng hay đã đóng mà không xóa dữ liệu.

**Cách dùng:** Gửi `{ "isActive": false, "reason": "Tạm ngừng áp dụng" }`; true để mở lại.

**Kết quả:** Nhận 200 với trạng thái mới. Public không còn trả thủ tục inactive; quản trị vẫn nhìn thấy.

**Trường hợp sai và cách xử lý:**

- Thiếu isActive → 400; id sai → 404.
- API này không tự xử lý/hủy các hồ sơ công dân đã nộp, không nên mô tả cho người dùng rằng toàn bộ hồ sơ liên
  quan đã bị hủy.

#### API 37 — Xem lịch sử phiên bản thủ tục

`GET /api/v1/procedure-manager/procedures/{id}/versions`

**Quyền / Header:** Bearer: PROCEDURE_MANAGER / IT_ADMIN

**Mục đích:** Đối chiếu nội dung trước và sau các lần thay đổi quy định.

**Cách dùng:** Gửi id thủ tục, chọn version từ danh sách và đọc snapshotData.

**Kết quả:** Nhận 200 với các version theo thứ tự giảm dần; snapshotData là object dữ liệu, không phải chuỗi
cần parse thêm.

**Trường hợp sai và cách xử lý:**

- Không có thủ tục → 404.
- Không coi version lớn nhất luôn là nội dung hiện tại: các lần cập nhật lưu snapshot bản trước sửa.
- API chỉ đọc lịch sử, không tự phục hồi một phiên bản.

#### API 38 — Xuất bản dữ liệu đã đối soát theo mã thủ tục

`POST /api/v1/procedure-manager/procedures/publish`

**Quyền / Header:** Bearer: PROCEDURE_MANAGER / IT_ADMIN

**Mục đích:** Nhận dữ liệu đã được cán bộ kiểm tra; tự phân biệt thêm mới hay cập nhật theo procedureCode.

**Cách dùng:** Gửi toàn bộ ReviewedProcedureInput theo mục 4.3. Nếu đang sử dụng draft đã lưu, ưu tiên API 45
để đồng thời hoàn tất draft và liên kết PDF.

**Kết quả:** Nhận 200 ở cả hai trường hợp: mã mới tạo thủ tục/version 1; mã cũ lưu lịch sử rồi cập nhật. Thủ
tục cũ giữ trạng thái hoạt động đang có.

**Trường hợp sai và cách xử lý:**

- Mã gõ nhầm nhưng trùng thủ tục khác có thể cập nhật nhầm thủ tục đó.
- Gửi lặp có thể sinh thêm version, nên tránh bấm nhiều lần; khi timeout kiểm tra kết quả trước khi gửi lại.
- Chưa đủ dữ liệu → 400; xung đột → 409.
- Publish thủ tục đang tắt không tự mở lại.


### Nhóm 2.3 — PDF & Bản nháp đối soát (`/api/v1/procedure-manager/drafts`)

Luồng chính: upload → đọc bản nháp/PDF → chỉnh và lưu → xác nhận xuất bản. Preview chỉ đọc thử, không lưu.
revision là mã chống ghi đè dữ liệu cũ; dùng giá trị mới nhất. AI/OCR tắt vẫn có thể đọc PDF có lớp chữ, nhưng
dữ liệu nghiệp vụ cần được hoàn thiện và đối soát.

#### API 39 — Đọc thử chữ từ PDF

`POST /api/v1/procedure-manager/drafts/extract-preview`

**Quyền / Header:** Bearer: PROCEDURE_MANAGER / IT_ADMIN

**Mục đích:** Kiểm tra PDF có đọc được chữ không, lấy text/gợi ý để hỗ trợ nhập liệu trước khi lưu.

**Cách dùng:** Chọn PDF ở multipart field `file`, gửi Bearer. Không cần Blob nhưng Procedure phải gọi được
AIOCR.

**Kết quả:** Nhận 200 với extractedText, payload và warnings. Không tạo draft, không lưu file, không trả
draftId. AI tắt thì có text nhưng payload cần điền thủ công.

**Trường hợp sai và cách xử lý:**

- File không đúng/ quá lớn → 400 hoặc 413; kết nối chưa cấu hình → 503; không đọc được/dịch vụ phụ thuộc lỗi →
  502; quá thời gian → 504.
- PDF toàn hình có thể không có text khi OCR tắt.
- Nhận 200 không có nghĩa nội dung đã đủ để publish; phải xem warnings.
- Biểu mẫu: AI tạo mỗi tệp/mẫu trong cột "Mẫu đơn, tờ khai" thành một `formDefinitions` riêng. Nếu văn bản nguồn có nhiều tệp `.doc/.docx` hơn số biểu mẫu AI trả, `warnings` có dòng `formDefinitions: Văn bản nguồn có N tệp mẫu…` — FE nên hiện nổi bật để cán bộ bổ sung mẫu còn thiếu (BE-04, 05/11).

#### API 40 — Upload PDF và tạo bản nháp có lưu trữ

`POST /api/v1/procedure-manager/drafts`

**Quyền / Header:** Bearer: PROCEDURE_MANAGER / IT_ADMIN

**Mục đích:** Giữ PDF gốc cùng bản nháp để cán bộ đối soát và công dân xem nguồn sau xuất bản.

**Cách dùng:** Gửi multipart `file` là PDF tối đa 20 MiB; cần Blob đã cấu hình. Giữ id trong response để gọi
API 42.

**Kết quả:** Nhận 202 với draft. Nếu trích xuất được bật, theo dõi xử lý tiếp; nếu tắt, chuyển sang đối soát
thủ công. Chưa có thủ tục công khai ở bước này.

**Trường hợp sai và cách xử lý:**

- Upload sai loại/quá lớn → 400/413; Blob chưa cấu hình → 503.
- 202 không có nghĩa AI đã xử lý xong.
- Upload lại cùng file có thể tạo bản nháp khác; kiểm tra draft trước khi thử lại vì lỗi mạng.

#### API 41 — Danh sách bản nháp

`GET /api/v1/procedure-manager/drafts`

**Quyền / Header:** Bearer: PROCEDURE_MANAGER / IT_ADMIN

**Mục đích:** Tìm các PDF đang chờ xử lý, cần đối soát, thất bại hoặc đã xuất bản.

**Cách dùng:** Gọi `?page=1&pageSize=10`, chọn id để mở bản nháp.

**Kết quả:** Nhận 200 với mảng thông tin ngắn gồm trạng thái và failureCode nếu có; chưa có toàn bộ
text/payload.

**Trường hợp sai và cách xử lý:**

- pageSize quá 50/trang sai → 400.
- Response là mảng trực tiếp, không có items/totalCount như danh sách thủ tục; FE đọc nhầm cấu trúc sẽ hiển
  thị sai dù API thành công.

#### API 42 — Mở bản nháp để đối soát

`GET /api/v1/procedure-manager/drafts/{id}`

**Quyền / Header:** Bearer: PROCEDURE_MANAGER / IT_ADMIN

**Mục đích:** Lấy text PDF, các cảnh báo và nội dung đang chỉnh cho màn hình đối soát.

**Cách dùng:** Dùng draftId từ API 40/41. Nếu đang Queued/Processing, kiểm tra lại định kỳ hợp lý; khi
NeedsReview thì cho chỉnh dữ liệu.

**Kết quả:** Nhận 200 với payload và revision mới nhất. Giữ revision để gửi khi lưu/xuất bản.

**Trường hợp sai và cách xử lý:**

- Nhầm procedureId với draftId → có thể 404.
- Failed không phải đã xuất bản; đọc failureCode/warnings.
- Không ghi đè nội dung người dùng đang gõ chỉ vì một lần polling trả về dữ liệu cũ.

#### API 43 — Lưu dữ liệu đã chỉnh của bản nháp

`PUT /api/v1/procedure-manager/drafts/{id}`

**Quyền / Header:** Bearer: PROCEDURE_MANAGER / IT_ADMIN

**Mục đích:** Lưu phần cán bộ đã đọc và sửa trước khi xuất bản.

**Cách dùng:** Gửi `{revision,payload}`; revision lấy từ lần đọc/lưu mới nhất, payload là object thông tin
thủ tục đã chỉnh. Dùng với draft NeedsReview hoặc Failed.

**Kết quả:** Nhận 200 và draft/revision mới; vẫn chưa công khai thủ tục. Lưu revision trả về cho thao tác tiếp
theo.

**Trường hợp sai và cách xử lý:**

- Dùng revision cũ hoặc draft đang xử lý/đã xuất bản → 409; tải lại và đối chiếu, không tự ghi đè.
- Payload quá lớn/sai dạng → 400/413.
- Lưu draft thành công chưa bảo đảm các trường đủ điều kiện xuất bản.

#### API 44 — Thử trích xuất lại bản nháp bị lỗi

`POST /api/v1/procedure-manager/drafts/{id}/retry`

**Quyền / Header:** Bearer: PROCEDURE_MANAGER / IT_ADMIN

**Mục đích:** Chạy lại xử lý sau khi đã sửa nguyên nhân lỗi như cấu hình dịch vụ.

**Cách dùng:** Chỉ dùng draft Failed; gửi `{revision}` mới nhất và cần bật xử lý trích xuất.

**Kết quả:** Nhận 200 với draft về trạng thái xếp hàng; dùng API 42 theo dõi tiếp.

**Trường hợp sai và cách xử lý:**

- Draft không Failed/revision cũ → 409; tính năng trích xuất tắt → 503; id không có → 404.
- Không gọi retry cho draft đang chạy và không nhầm retry với bước sửa thủ công.

#### API 45 — Xác nhận bản nháp và xuất bản chính thức

`POST /api/v1/procedure-manager/drafts/{id}/publish`

**Quyền / Header:** Bearer: PROCEDURE_MANAGER / IT_ADMIN

**Mục đích:** Hoàn tất đối soát, đưa nội dung vào danh mục chính thức cùng PDF gốc và lịch sử phiên bản.

**Cách dùng:** Đọc PDF, sửa và lưu qua API 43 trước; lấy revision mới, gửi
`{ "revision": "<revision thực tế>", "confirmed": true }` khi cán bộ xác nhận.

**Kết quả:** Nhận 200 với chi tiết thủ tục; draft chuyển Published. Việc ghi draft/thủ tục/version nằm trong
transaction.

**Trường hợp sai và cách xử lý:**

- Chưa xác nhận/dữ liệu thiếu → 400; revision cũ, draft chưa sẵn sàng hoặc đã Published → 409; thiếu draft →
  404.
- Không lấy URL tùy ý trong payload để thay nguồn: backend dùng PDF của draft.
- Không gửi lại để tạo version tiếp theo; dùng luồng cập nhật phù hợp.

#### API 46 — Mở PDF gốc của bản nháp

`GET /api/v1/procedure-manager/drafts/{id}/source`

**Quyền / Header:** Bearer: PROCEDURE_MANAGER / IT_ADMIN

**Mục đích:** Hiển thị PDF bên cạnh dữ liệu nhập để cán bộ kiểm tra từng trường.

**Cách dùng:** Gọi với draftId, lấy url trả về để hiển thị PDF/mở tab.

**Kết quả:** Nhận 200 với URL có thời hạn 600 giây; không cần chờ bản nháp được xuất bản.

**Trường hợp sai và cách xử lý:**

- id sai → 404; lưu trữ chưa cấu hình → 503.
- URL hết hạn thì xin URL mới; không đưa link bản nháp cho công dân thay API 32 và không lưu SAS làm liên kết
  vĩnh viễn.


### Nhóm 2.3 — Hoàn thiện quản trị thủ tục theo yêu cầu FE (06/10/2026)

Tám API dưới đây yêu cầu Bearer token có role PROCEDURE_MANAGER hoặc IT_ADMIN theo policy ProcedureManager.
Role MANAGER quản lý phường không tự có quyền quản lý thủ tục. Token sai/hết hạn trả 401; thiếu role trả 403.
Các lỗi nghiệp vụ trả ProblemDetails tiếng Việt với code, traceId và errors khi có lỗi trường dữ liệu.
Đây là API đã triển khai trong source; cần build/deploy bản mới để xuất hiện trên Swagger Azure.

#### API 66 — Quản lý xem chi tiết cả thủ tục đã tắt

**Method & Đường dẫn:** `GET /api/v1/procedure-manager/procedures/{id}`

**Mục đích:** Cán bộ mở form chỉnh sửa thủ tục, kể cả isActive=false, không cần bật công khai trước.

**Cách dùng:** Lấy id từ danh sách quản trị, không body. FE quản trị chuyển sang endpoint này thay vì
GET public `/api/v1/procedures/{id}`.

**Kết quả:** 200 ProcedureDetailDto đầy đủ contentPayload, checklistSchema, formDefinitions, trạng thái,
OriginalPdfUrl/PdfFileName nếu có. API public vẫn 404 với thủ tục đã tắt.

**Lỗi và xử lý:** 404 khi không có thủ tục → tải lại danh sách. Không dùng URL PDF thô để đọc private Blob;
dùng API source thích hợp. API này không thay đổi trạng thái công khai.

#### API 67 — Xóa bản nháp PDF không dùng nữa

**Method & Đường dẫn:** `DELETE /api/v1/procedure-manager/drafts/{id}`

**Mục đích:** Loại bỏ file tải nhầm hoặc bản nháp không sử dụng, đồng thời dọn PDF trên Blob.

**Cách dùng:** Không body. Cho phép NeedsReview, Failed, Queued; trạng thái Deleting được phép thử xóa lại.
FE nên yêu cầu người dùng xác nhận vì thao tác thành công không khôi phục bản nháp được.

**Kết quả:** 204, không body; PDF và bản ghi đã xóa. FE bỏ dòng khỏi danh sách.
Backend ghi nhận Deleting trước khi xóa Blob; trạng thái này ngăn sửa, publish và worker lấy lại bản nháp.

**Lỗi và xử lý:**

- 404: bản nháp không còn tồn tại, kể cả đã xóa trước đó → tải lại danh sách.
- 409 draft.delete_conflict: đang Processing, đã Published hoặc PDF còn được thủ tục/lịch sử tham chiếu.
  Không xóa PDF của thủ tục đã xuất bản; với Processing chờ xử lý kết thúc rồi thử lại nếu cần.
- 503 draft.storage_unavailable: Blob chưa cấu hình hoặc thao tác Blob lỗi → sửa cấu hình/kết nối rồi gọi
  DELETE lại. Nếu đã chuyển Deleting thì bản ghi vẫn tồn tại để retry, không cho sửa/xuất bản.
- Database lỗi sau khi Blob đã xóa: lần gọi DELETE tiếp theo có thể hoàn tất dọn bản ghi; chưa có worker
  tự retry xóa, FE/cán bộ phải gọi lại. Không có transaction phân tán giữa PostgreSQL và Blob.

#### API 68 — Thêm danh mục thủ tục

**Method & Đường dẫn:** `POST /api/v1/procedure-manager/categories`

**Mục đích:** Thêm lĩnh vực để chọn khi tạo/sửa thủ tục hoặc lọc danh sách.

**Cách dùng:** Gửi JSON:

```json
{ "categoryName": "Môi trường", "description": "Thủ tục thuộc lĩnh vực môi trường" }
```

Tên bắt buộc, tối đa 255 ký tự; description tùy chọn, tối đa 4000 ký tự. Backend bỏ khoảng trắng đầu/cuối.

**Kết quả:** 201 ProcedureCategoryDto `{id, categoryName, description}`; description null được bỏ khỏi JSON.
Dùng id mới cho categoryId. Tải lại danh sách bằng GET `/api/v1/procedures/categories`.

**Lỗi và xử lý:** 400 khi thiếu tên/quá dài; 409 category.name_exists khi trùng tên (không phân biệt hoa/thường)
→ chọn danh mục đã có hoặc nhập tên khác. Migration AlignCategoryIdentitySequence cần được áp dụng trước
để ID sinh tự động không trùng các danh mục seed 1–3.

#### API 69 — Sửa tên/mô tả danh mục

**Method & Đường dẫn:** `PUT /api/v1/procedure-manager/categories/{id}`

**Mục đích:** Chỉnh thông tin lĩnh vực; giữ nguyên id và liên kết với các thủ tục hiện có.

**Cách dùng:** Body giống API 68, gửi đầy đủ tên/mô tả mong muốn. Bỏ description hoặc gửi null/rỗng sẽ xóa mô tả.

**Kết quả:** 200 ProcedureCategoryDto. FE cập nhật nhãn danh mục trong dropdown và tải lại danh sách cần thiết.

**Lỗi và xử lý:** 400 dữ liệu sai, 404 category.not_found khi danh mục không còn tồn tại,
409 category.name_exists nếu tên đã thuộc danh mục khác. Sửa tên không tạo version thủ tục.

#### API 70 — Xóa danh mục trống

**Method & Đường dẫn:** `DELETE /api/v1/procedure-manager/categories/{id}`

**Mục đích:** Dọn lĩnh vực không còn dùng.

**Cách dùng:** Không body. Phải chuyển mọi thủ tục đang liên kết sang danh mục khác trước, kể cả thủ tục inactive.

**Kết quả:** 204 không body. FE bỏ danh mục khỏi danh sách.

**Lỗi và xử lý:** 404 nếu không tồn tại; 409 category.in_use kèm thông báo không thể xóa danh mục đang có
thủ tục liên kết. Lịch sử snapshot vẫn giữ categoryId cũ: nếu chỉ còn tham chiếu lịch sử thì được xóa,
nhưng rollback về danh mục đã xóa sẽ bị chặn 409 và cần đối soát/cập nhật thủ công.

#### API 71 — Khôi phục nội dung từ phiên bản lịch sử

**Method & Đường dẫn:** `POST /api/v1/procedure-manager/procedures/{id}/versions/{versionNumber}/rollback`

**Mục đích:** Khôi phục nội dung sai mà không phải nhập lại từng trường và không mất lịch sử.

**Cách dùng:** Lấy versionNumber từ API lịch sử (không dùng GUID versionId ở route này), gửi:

```json
{
  "reason": "Khôi phục nội dung trước khi chỉnh nhầm",
  "decisionNumber": "QD-2026-01",
  "effectiveDate": "2026-10-06"
}
```

Reason bắt buộc, tối đa 4000 ký tự; decisionNumber bắt buộc, tối đa 100 ký tự; effectiveDate là ngày hợp lệ.
Backend khóa thủ tục, chụp trạng thái trước rollback vào version kế tiếp rồi khôi phục dữ liệu snapshot
đã chọn trong cùng transaction. Giữ nguyên id, createdAt, isActive và lý do bật/tắt hiện tại; cập nhật updatedAt.
Số quyết định trong contentPayload được thay bằng decisionNumber của lần khôi phục này.

**Kết quả:** 200 ProcedureDetailDto. Lịch sử mới giữ snapshot TRƯỚC rollback theo quy ước version hiện có;
`snapshotData.rollback` ghi restoredFromVersion, reason, changedBy, decisionNumber, effectiveDate.
Không xóa/sửa các version cũ. FE tải lại chi tiết và lịch sử sau thành công.

**Lỗi và xử lý:**

- 400 khi body/số phiên bản sai; 404 khi thủ tục hoặc phiên bản của thủ tục không tồn tại.
- 409 procedure.invalid_snapshot khi snapshot thiếu/sai dữ liệu → đối soát và sửa thủ công.
- 409 procedure.category_not_found khi danh mục lịch sử đã bị xóa; procedure.code_exists khi mã cũ đã được
  thủ tục khác dùng → cập nhật thủ công với danh mục/mã phù hợp.
- Thủ tục đang tắt vẫn tắt sau rollback. Gọi lại là một hành động rollback mới, có version mới;
  FE không tự retry khi chưa biết lần trước thành công hay chưa.

#### API 72 — Danh sách biểu mẫu để chọn cho thủ tục

**Method & Đường dẫn:** `GET /api/v1/procedure-manager/document-forms?page=1&pageSize=50&searchCode=CT`

**Mục đích:** Cán bộ chọn formTemplateId từ dropdown, không nhập GUID thủ công.

**Cách dùng:** Không body. Page từ 1 đến 1000000, pageSize 1–100; searchCode tùy chọn, tối đa 100 ký tự.
Procedure gọi DocumentForm qua HTTP và chỉ lấy biểu mẫu active; tự động chuyển tiếp header Authorization của người gọi sang DocumentForm (yêu cầu policy DocumentUser). Cấu hình DocumentForm__BaseUrl phải trỏ
đúng service (Compose dùng http://document-form:8080/, local mặc định http://localhost:5004/).

**Kết quả:** 200 mảng `{id, formCode, formName, formType}` của trang yêu cầu; dùng id làm formTemplateId.
API này không trả metadata phân trang; khi cần thêm, FE gọi trang kế tiếp cho đến mảng rỗng.
Hợp đồng DocumentForm hiện cung cấp mẫu DOCX, nên formType là DOCX_TEMPLATE; chưa có danh sách mẫu
ONLINE_INTERACTIVE riêng. Mẫu chưa có file Word vẫn có thể xuất hiện; cần kiểm tra mẫu trước khi sử dụng.

**Lỗi và xử lý:** 400 query sai; 502 document_form.invalid_response khi dữ liệu nguồn sai;
503 khi thiếu địa chỉ hoặc DocumentForm không sẵn sàng; 504 timeout. Không hiển thị mảng rỗng giả khi service lỗi.
Không truy vấn chéo database, không đưa secret liên dịch vụ vào FE.

#### API 73 — Đọc PDF gốc của một phiên bản lịch sử

**Method & Đường dẫn:** `GET /api/v1/procedure-manager/procedures/{id}/versions/{versionId}/source`

**Mục đích:** Mở PDF của phiên bản cũ để đối chiếu, kể cả thủ tục hiện đã tắt hoặc đã thay PDF mới.

**Cách dùng:** Lấy GUID id của version từ API lịch sử (không dùng versionNumber), không body.

**Kết quả:** 200 `{url, expiresInSeconds: 600}`, Cache-Control no-store. URL chỉ có quyền đọc và hết hạn
sau 10 phút; FE xin link mới khi hết hạn, không lưu SAS vào dữ liệu thủ tục.

**Lỗi và xử lý:** 404 khi version không thuộc thủ tục, không có PDF đã upload qua draft, hoặc Blob đã mất;
503 khi cấu hình/lưu trữ chưa sẵn sàng. Hệ thống chỉ ký URL của Blob ghi nhận trong draft Published của
thủ tục đó, không tự ký URL ngoài hoặc URL tùy ý trong snapshot.

## 3. Document & Form Service — chỉnh sửa DOCX trên web

**Phân quyền từ 08/10/2026:** toàn bộ 5 API `/api/v1/form-templates` và các route con yêu cầu
Bearer JWT có role `PROCEDURE_MANAGER`; toàn bộ 6 API `/api/v1/citizen/submissions` và các route con
đòi role `REGISTERED_CITIZEN`. Không tự cấp quyền cho IT_ADMIN. Request/body và status thành công
ở bảng dưới giữ nguyên. Mọi API trong hai bảng có thể trả **401** (thiếu/sai/hết hạn token: đăng nhập lại)
hoặc **403** (sai role: dùng tài khoản đúng quyền). Lỗi auth là ProblemDetails có code/traceId.

`applicantId` vẫn có trong query/multipart/JSON nhưng phải bằng claim `sub` (UUID khác rỗng) trong JWT
đã xác thực; không dùng UUID giả khi test với token thật. Sai applicantId trả403 trước khi đọc/ghi đơn.
Swagger: đăng nhập IAM lấy access token → Authorize → dán token; đổi token khi chuyển cụm API.
DocumentForm cấu hình `Jwt__Key` (>=32 byte), `Jwt__Issuer`, `Jwt__Audience` giống IAM; Docker Compose
đọc khóa từ `JWT_KEY`. Không có khóa mặc định; thiếu cấu hình thì startup từ chối chạy.

Với yêu cầu khóa cả cụm FormTemplates, người dân không gọi được GET mẫu/download mẫu ở cụm này.
Luồng FE mở mẫu lần đầu và client nội bộ Procedure gọi FormTemplates phải được thiết kế lại quyền đọc
hoặc endpoint citizen riêng trước khi tích hợp luồng đó. Không đưa token quản lý vào FE người dân.
Health vẫn không yêu cầu token. Đã deploy phân quyền lên Azure ngày 08/10/2026 (image roles-20261008-01); Swagger Bearer và request không token401 đã được xác minh.


Luồng hiện tại (07/10/2026): admin upload mẫu DOCX nguyên bản; FE tải binary vào editor Word trên web;
người dân sửa trong editor; FE export DOCX và gửi lại khi lưu nháp. Backend lưu nguyên byte, không sinh
trang khai báo bổ sung, không yêu cầu schema, mapping hay placeholder. File người dân nằm ở blob riêng.
Mẫu gốc không bị ghi đè khi người dân lưu. Việc hiển thị và bảo toàn bố cục khi chỉnh sửa phụ thuộc editor FE.

DocumentForm quản lý **một đơn**, không quản lý toàn bộ thủ tục/giấy tờ. Procedure giữ templateId trong
thành phần hồ sơ; Workflow có thể tham chiếu submissionId khi hoàn thành đơn. Không truy vấn chéo database.

### 3.1. Nhóm mẫu DOCX (admin quản lý, người dân đọc)

| API | Ai gọi, lúc nào và request | Thành công | Lỗi thường gặp và cách xử lý |
|---|---|---|---|
| `GET /api/v1/form-templates` | Admin lấy danh sách; query page=1,pageSize=20,isActive=true,searchCode tùy chọn. | 200 danh sách phân trang | 400 query không hợp lệ: sửa phân trang. |
| `POST /api/v1/form-templates` | Admin tạo mẫu; JSON `{ "code":"DON_01", "title":"Đơn mẫu" }`. | 201, lưu `id` làm templateId | 400 thiếu dữ liệu; 409 trùng code: dùng mẫu đã có hoặc code khác. |
| `GET /api/v1/form-templates/{templateId}` | FE gọi khi người dân chọn “Điền đơn”. | 200 metadata, `onlineReady=true` khi active và có file; không còn schemaDefinition/templateVersionId | 404: kiểm tra ID; onlineReady=false: admin upload DOCX hoặc kiểm tra trạng thái. |
| `POST /api/v1/form-templates/{templateId}/upload-docx` | Admin thêm/thay mẫu chính thức; multipart field `file` (`.docx` hoặc `.doc`), tối đa 20 MiB. `.docx`: OpenXML hợp lệ, không macro. `.doc`: OLE2 binary hợp lệ, không macro. | 200 `{templateId,blobUrl}`; blob mới, bytes nguyên bản | 400 rỗng/hỏng/sai đuôi/quá lớn: chọn file Word hợp lệ (.docx hoặc .doc); 404 sai templateId. |
| `GET /api/v1/form-templates/{templateId}/download-docx` | FE fetch binary rồi import vào editor khi bắt đầu đơn mới; admin đối chiếu mẫu. | 200 binary DOCX nguyên bản | 404 thiếu mẫu/file: kiểm tra ID hoặc upload lại. |

#### Tải phôi mẫu đơn công khai — không cần đăng nhập (BE-J, 10/11/2026)

`GET /api/v1/public/form-templates/{templateId}/download-docx` — `AllowAnonymous`, không gửi token.

- **Mục đích:** trang thủ tục công khai (`/thu-tuc/{id}`) cho khách chưa đăng nhập bấm **Tải mẫu** và **Xem** phôi mẫu đơn trống, như Cổng DVC. FE dùng cùng API cho cả hai nút (Xem = tải file rồi hiển thị bằng `docx-preview`). Người đã đăng nhập có thể tiếp tục dùng API có token ở trên.
- **Cách gọi:** `templateId` lấy từ `formDefinitions[].formTemplateId` của thủ tục.
- **Thành công:** 200, nội dung DOCX (`application/vnd.openxmlformats-officedocument.wordprocessingml.document`), header `Content-Disposition` có tên file theo tên mẫu (ví dụ `Mẫu số 25 Đơn đăng ký biến động.docx`, ký tự không hợp lệ bị bỏ, tối đa 150 ký tự).
- **Lỗi:** 404 `document.template_not_found` (ProblemDetails) khi mẫu không tồn tại, đã xóa, đã tạm ngừng (`isActive = false`) hoặc chưa có file — không phân biệt các trường hợp. 429 `document.rate_limited`, `Retry-After: 60` khi một IP gọi quá 60 lần/phút (cấu hình `PublicForms:MaxRequestsPerMinutePerIp`); FE báo "thử lại sau 1 phút", không tự gọi lại.
- **Không mở:** `GET /api/v1/form-templates/{id}` (chi tiết) và mọi API quản trị mẫu vẫn bắt đăng nhập (401).

### 3.2. Nhóm đơn của người dân

| API | Ai gọi, lúc nào và request | Thành công | Lỗi thường gặp và cách xử lý |
|---|---|---|---|
| `POST /api/v1/citizen/submissions/draft` | FE lần đầu lưu: multipart `templateId`, `applicantId`, `file` (DOCX export từ editor). | 201 `{submissionId,status:"Draft",fileName,fileSizeBytes,updatedAt,message}` | 400 file/ID không hợp lệ; 404 mẫu chưa upload/không có; 409 mẫu inactive; 415 gửi JSON: đổi multipart; 503 Blob lỗi: thử lại. |
| `PUT /api/v1/citizen/submissions/{submissionId}/draft` | FE lưu tiếp: multipart `applicantId`, `file`. Không đổi templateId. | 200 cùng DTO lưu nháp; file mới được lưu nguyên byte | 400 đơn đã chốt/file lỗi; 403 sai chủ; 404 thiếu đơn/mẫu; 409 xung đột: tải lại trước khi lưu; 503 Blob lỗi. |
| `GET /api/v1/citizen/submissions?applicantId=...` | FE màn hình “Đơn của tôi”; thêm status,page,pageSize nếu cần. | 200 phân trang metadata | 403 applicantId thiếu/không khớp JWT; 400 page/pageSize/status sai: sửa query. |
| `GET /api/v1/citizen/submissions/{submissionId}?applicantId=...` | FE mở lại đơn, đọc status trước khi mở editor. | 200 metadata (id,templateId,applicantId,fileName,fileSizeBytes,status,…); không formData/schema | 403 sai chủ; 404 không tồn tại: kiểm tra ID. |
| `GET /api/v1/citizen/submissions/{submissionId}/download-docx?applicantId=...` | FE mở **bản đã sửa**, kể cả sau khi admin đổi mẫu; có thể dùng để tải/in. | 200 binary đúng file đã lưu gần nhất | 403 sai chủ; 404 thiếu đơn/blob: kiểm tra ID hoặc khôi phục file. |
| `POST /api/v1/citizen/submissions/{submissionId}/submit` | Sau khi lưu thành công và người dân xác nhận hoàn thành; JSON `{ "applicantId":"UUID" }`. | 200 status=Submitted, khóa sửa nháp | 400 đã chốt; 403 sai chủ; 404 thiếu đơn/file; 409 xung đột: mở lại kiểm tra. |

File phải là DOCX hợp lệ không macro, tối đa 20 MiB; ZIP tối đa 5.000 entries/100 MiB giải nén.
Backend không thể suy ra tất cả chỗ trống đã điền từ DOCX tùy ý. `submit` xác nhận của người dân,
không phải kiểm tra required fields hay nộp toàn bộ hồ sơ hành chính. FE cần lưu thành công trước khi submit.

Đã bỏ API `PUT .../online-config`; luồng JSON formData cũ không còn được nhận. Các cột lịch sử
schema/version trong database được giữ để không mất dữ liệu cũ; không cần migration cho thay đổi này.

Lỗi nhóm Citizen dùng ProblemDetails (`status,title,detail,code,traceId`); model binding dùng
ValidationProblemDetails. Nhóm template giữ `{code,message}` cho lỗi nghiệp vụ. FE đọc HTTP status trước.
Hiện applicantId vẫn theo hợp đồng tích hợp sẵn có; controller chưa tự xác thực JWT/Authorize.
Danh tính này cần đến từ lớp xác thực tin cậy của hệ thống, không coi việc có UUID là xác thực.

### 3.3. Nhóm Giấy tờ Minh chứng (TASK-17 — Supporting Documents)

| API | Ai gọi, lúc nào và request | Thành công | Lỗi thường gặp và cách xử lý |
|---|---|---|---|
| `POST /api/v1/applications/{applicationId}/supporting-documents` | Người dân/cán bộ đính kèm file minh chứng (CCCD, giấy khai sinh...); multipart `file` + optional `checklistId`. | 201 `{id, applicationId, checklistId, fileName, blobUrl, fileSizeBytes, contentType, createdAtUtc}` | 400 file rỗng, > 20MB, đuôi file không hỗ trợ (.pdf, .jpg, .jpeg, .png, .doc, .docx, .heic, .heif, .webp — từ 12/11/2026 ảnh HEIC/HEIF/WebP được tự chuyển thành .jpg, xem DOC-HEIC-01); 503 Blob upload lỗi. |
| `GET /api/v1/applications/{applicationId}/supporting-documents` | FE hiển thị danh sách toàn bộ giấy tờ minh chứng đã tải lên của hồ sơ. | 200 danh sách `SupportingDocumentDto` | 401 chưa đăng nhập; 400 applicationId không hợp lệ. |
| `DELETE /api/v1/supporting-documents/{documentId}` | Người dân/cán bộ xóa 1 giấy tờ minh chứng (soft-delete). | 204 No Content | 404 không tìm thấy file minh chứng; 401 chưa đăng nhập. |
| `GET /api/v1/supporting-documents/{documentId}/download` | FE tải về hoặc mở xem file minh chứng trực tiếp từ Azure Blob. | 200 binary stream (`application/octet-stream` hoặc MIME gốc) | 404 `document.supporting_document_not_found` (không có bản ghi) hoặc, từ 25/11/2026, 404 `document.file_missing` "Tệp không còn trên hệ thống lưu trữ…" khi bản ghi còn nhưng blob đã mất (DOC-FILE-MISSING-01; FE nên mời tải lên lại). Áp dụng cả `/preview` và tải PDF đã tạo; 401 chưa đăng nhập. |

### 3.4. Nhóm Văn bản kết xuất PDF (TASK-18 — Generated Documents)

**Validation bắt buộc:** Cả công dân và cán bộ chỉ được xuất PDF khi Workflow DOCUMENTS_READY và submission ReadyForDownload, đúng phạm vi truy cập. Đây là giấy tờ mang đến phường.

PDF xuất ra **không chứa comment của cán bộ**: backend dùng `DocxCommentStripper` (OpenXML SDK) để xóa toàn bộ Word comments (`CommentRangeStart`, `CommentRangeEnd`, `CommentReference`, `WordprocessingCommentsPart`) khỏi DOCX trước khi gửi sang Gotenberg. Người dân in PDF sạch để nộp giấy tờ.

| API | Ai gọi, lúc nào và request | Thành công | Lỗi thường gặp và cách xử lý |
|---|---|---|---|
| `POST /api/v1/applications/{applicationId}/generate-pdf` | **Người dân** kích hoạt sau khi hồ sơ được cán bộ duyệt (`Status=ReadyForDownload`). Multipart: bắt buộc `submissionId` đã lưu và thuộc hồ sơ; `documentType` mặc định `ORIGINAL_SUBMISSION`. Không truyền file thay thế. **Từ 05/12/2026 (DOC-PDF-DEDUP-01):** nếu đã có bản PDF cùng `(submissionId, documentType)` sinh từ thời điểm xác nhận gần nhất (`ReviewedAt`) và file Blob còn tồn tại, BE trả lại ngay bản đó thay vì render lại; 2 request song song được khóa tuần tự theo `(submissionId, documentType)`. | 200 `{id, applicationId, submissionId, documentType, pdfBlobUrl, createdAtUtc}` | 400 `document.submission_not_ready` — hồ sơ chưa được duyệt; 403 không phải chủ hồ sơ; 404 không tìm thấy submission; 503 Blob/Render lỗi. |
| `GET /api/v1/applications/{applicationId}/generated-documents` | FE lấy danh sách PDF đã sinh cho hồ sơ. | 200 danh sách `GeneratedDocumentDto` | 401 chưa đăng nhập; 400 applicationId không hợp lệ. |
| `GET /api/v1/generated-documents/{documentId}/download` | Người dân/cán bộ tải file PDF giấy tờ chuẩn bị để in hoặc đóng dấu. | 200 binary stream `application/pdf` | 404 không tìm thấy document hoặc blob bị xóa; 400 hồ sơ chưa được duyệt (người dân). |

### 3.5. Nhóm Cán bộ xét xác nhận giấy tờ sẵn sàng (Officer Review Flow)

**Ai sử dụng:** Cán bộ phòng tiếp nhận (`FRONT_DESK_OFFICER`), Quản lý (`MANAGER`), Quản lý thủ tục (`PROCEDURE_MANAGER`), IT Admin (`IT_ADMIN`). Tất cả đều cần JWT Bearer token hợp lệ với đúng role.

**Luồng đầy đủ:**
1. Người dân điền DOCX trên web editor → lưu nháp → nộp hồ sơ (`Status: Submitted`)
2. Cán bộ tải DOCX về (`GET .../download-docx`) → mở trên web editor → thêm comment/ghi chú
3. Cán bộ lưu DOCX có comment về backend (`PUT .../annotate-docx`) — `Status` **không thay đổi**
4a. Nếu cần sửa: cán bộ gọi `POST .../request-revision` → `Status: RevisionRequested`  
    → Người dân tải DOCX về, **thấy comment của cán bộ** → sửa → lưu lại → nộp lại  
4b. Nếu OK: cán bộ gọi `POST .../confirm-readiness` → `Status: ReadyForDownload`
5. Người dân gọi `generate-pdf` → BE strip comment → PDF sạch → in & nộp

**Base path:** `/api/v1/officer/submissions`  
**Auth:** Bearer + role officer (xem danh sách trên)

| API | Mô tả | Request | Thành công | Lỗi thường gặp |
|---|---|---|---|---|
| `GET /{submissionId}/download-docx` | Cán bộ tải DOCX hiện tại của hồ sơ (có thể đã có comment nếu đã annotate trước). Dùng để đọc nội dung người dân điền hoặc thêm comment (nếu là cán bộ đang thụ lý). Hỗ trợ cả cán bộ cùng phường (DOC-READ-WARD-01, hồ sơ không phải `DRAFT`, không phải của chính mình) và chuyên viên đang tham vấn hồ sơ ở chế độ chỉ đọc. | — | 200 binary DOCX stream | 403 không phải officer / hồ sơ của chính mình / chưa được phân công hay tham vấn hợp lệ; 404 không tìm thấy hồ sơ; 400 blob bị xóa. |
| `PUT /{submissionId}/annotate-docx` | Cán bộ lưu lại DOCX **có comment** từ web editor. DOCX mới thay thế bản hiện tại trong Blob. `Status` giữ nguyên (`Submitted` hoặc `RevisionRequested`). Người dân sẽ thấy comment khi mở lại. | `multipart/form-data`: trường `file` (DOCX ≤ 20MB) | 200 `{submissionId, status, fileName, fileSizeBytes, updatedAt, message}` | 403 không phải officer; 404 hồ sơ không tồn tại; 400 file rỗng/không hợp lệ/không phải DOCX; 400 status không phải `Submitted`/`RevisionRequested`; 503 Blob upload lỗi. |
| `POST /{submissionId}/request-revision` | Cán bộ trả hồ sơ lại và yêu cầu người dân sửa. Thường gọi **sau** `annotate-docx` để người dân biết cần mở lại file có comment. `Status: Submitted → RevisionRequested`. | JSON: `{ "comment": "Cần bổ sung giấy khai sinh." }` | 200 `{submissionId, status, ...}` | 403 không phải officer; 404 hồ sơ không tồn tại; 400 status không phải `Submitted`; 400 comment rỗng. |
| `POST /{submissionId}/confirm-readiness` | Cán bộ phê xác nhận giấy tờ sẵn sàng. `Status: Submitted → ReadyForDownload`. Sau bước này người dân mới được gọi `generate-pdf`. | JSON: `{}` (officerId lấy tự động từ JWT `sub` claim) | 200 `{submissionId, message: "Workflow đã xác nhận giấy tờ sẵn sàng và đồng bộ đơn.", ...}` | 403 không phải officer; 404 hồ sơ không tồn tại; 400 status không phải `Submitted`. |

**Lưu ý quan trọng cho FE:**
- **Thứ tự annotate → request-revision:** Cán bộ nên `PUT annotate-docx` trước rồi mới `POST request-revision`. Có thể gọi `request-revision` mà không annotate nếu chỉ cần comment text qua trường `comment`.
- **Người dân download DOCX sau revision:** Citizen dùng `GET /api/v1/citizen/submissions/{id}/download-docx` (endpoint của citizen) để tải về DOCX có comment của cán bộ — đây là cùng một file blob vừa được officer annotate.
- **PDF không có comment:** Comment của cán bộ chỉ tồn tại trong DOCX. Khi người dân `generate-pdf`, backend tự động xóa trước khi render. Comment không cần phải được xóa thủ công.


## 4. AIOCR Service (Trích xuất dữ liệu PDF)

**Chịu trách nhiệm:** Đọc chữ PDF và thực hiện các bước AI/OCR khi được cấu hình. Service Procedure gọi nội
bộ; FE dùng API preview/draft của Procedure.

### Nhóm 4.1 — Trích xuất PDF nội bộ

Request là bytes PDF trực tiếp, không phải multipart. Service key chỉ dùng phía backend.

#### API 53 — Service Procedure nhờ AIOCR trích xuất PDF

`POST /internal/v1/procedure-extractions`

**Quyền / Header:** `X-Service-Key`

**Mục đích:** Kết nối hai service: Procedure gửi file, AIOCR đọc chữ và có thể gọi AI/OCR tùy cấu hình. Người
dùng FE không gọi API này trực tiếp.

**Cách dùng:** Backend gửi bytes PDF với Content-Type application/pdf và X-Service-Key đã cấu hình. Không dùng
multipart và không thay service key bằng access token người dùng.

**Kết quả:** Nhận 200 với text, payload, warnings. Đọc chữ PDF, OCR ảnh và AI hiểu nội dung là các bước riêng;
AI/OCR tắt vẫn có thể đọc được PDF có lớp chữ.

**Trường hợp sai và cách xử lý:**

- Key sai → 401; tính năng/key chưa cấu hình → 503; PDF không hợp lệ → 400; quá giới hạn → 413; xử lý phụ
  thuộc lỗi/timeout → 502/504.
- Không đưa service key vào mã FE.
- Payload trống nhưng có text khi AI tắt không phải bằng chứng trích xuất text thất bại.


## 5. YARP Gateway & Endpoints hệ thống chung

**Chịu trách nhiệm:** Gateway tiếp nhận và chuyển tiếp request đến service phù hợp; các service tự thực thi
quyền nghiệp vụ. Health/root phục vụ nhận biết tiến trình, không phải API nghiệp vụ.

### Nhóm 5.1 — Kiểm tra service và Swagger

- **Method & Đường dẫn:** `GET /health`
  - **Service:** Gateway và cả 6 service
  - **Mục đích & Cách sử dụng:** Mở tại đúng base URL để kiểm tra ứng dụng phản hồi; thông thường 200 với
    `Healthy`.
  - **Lưu ý khi kết quả không như mong đợi:** Chưa kiểm tra đầy đủ PostgreSQL/Blob/AI; không dùng Healthy để
    kết luận mọi API sẵn sàng. Không kết nối được thì kiểm tra tiến trình/port.

- **Method & Đường dẫn:** `GET /`
  - **Service:** 6 service, không gồm Gateway
  - **Mục đích & Cách sử dụng:** Trả tên microservice; DocumentForm có thêm version/status.
  - **Lưu ý khi kết quả không như mong đợi:** 200 không chứng minh database hoạt động. Root Gateway không có
    endpoint này.

- **Method & Đường dẫn:** `GET /swagger/index.html`
  - **Service:** IAM, Procedure, DocumentForm khi Development
  - **Mục đích & Cách sử dụng:** Giao diện thử API: Try it out → điền dữ liệu → Execute; Authorize nếu cần
    token.
  - **Lưu ý khi kết quả không như mong đợi:** 404 có thể vì sai service hoặc không bật Development, không nhất
    thiết lỗi đăng nhập.

- **Method & Đường dẫn:** `GET /swagger/v1/swagger.json`
  - **Service:** IAM, Procedure, DocumentForm khi Development
  - **Mục đích & Cách sử dụng:** Bản mô tả OpenAPI để công cụ đọc hợp đồng API.
  - **Lưu ý khi kết quả không như mong đợi:** Không phải dữ liệu nghiệp vụ; các service còn lại chưa có
    Swagger tương ứng.


ApplicationWorkflow đã có API hồ sơ (xem mục TASK-11 bên dưới); AnalyticsSystem mới có root/health. Tổng cộng có 6 root và 7
health endpoint theo host.

### Nhóm 5.2 — Các tuyến chuyển tiếp của Gateway (local: cổng 5000)

`ANY` nghĩa Gateway chuyển tiếp method của request; không có nghĩa service đích chấp nhận mọi method. `{**}`
thể hiện phần đường dẫn còn lại.

- **Method & Đường dẫn:** `ANY /api/v1/auth/{**}`
  - **Service đích:** IAM
  - **Mục đích & Cách sử dụng:** Đăng ký/đăng nhập/refresh/logout, giữ nguyên route. Dùng tuyến này để khớp
    Path cookie refresh.

- **Method & Đường dẫn:** `ANY /api/v1/users/{**}`
  - **Service đích:** IAM
  - **Mục đích & Cách sử dụng:** Thông tin người dùng và hồ sơ, giữ nguyên route.

- **Method & Đường dẫn:** `ANY /api/v1/accounts/{**}`
  - **Service đích:** IAM
  - **Mục đích & Cách sử dụng:** Quản trị tài khoản, giữ nguyên route.

- **Method & Đường dẫn:** `ANY /api/v1/rbac/{**}`
  - **Service đích:** IAM
  - **Mục đích & Cách sử dụng:** Quản lý vai trò/quyền, giữ nguyên route.

- **Method & Đường dẫn:** `ANY /api/v1/procedures/{**}`
  - **Service đích:** Procedure
  - **Mục đích & Cách sử dụng:** Danh mục công dân, chi tiết và nguồn PDF, giữ nguyên route.

- **Method & Đường dẫn:** `ANY /api/v1/procedure-manager/{**}`
  - **Service đích:** Procedure
  - **Mục đích & Cách sử dụng:** Quản trị thủ tục và draft, giữ nguyên route.

- **Method & Đường dẫn:** `ANY /api/document-form/{**}`
  - **Service đích:** DocumentForm
  - **Mục đích & Cách sử dụng:** Bỏ prefix `/api/document-form`. Ví dụ
    `/api/document-form/api/v1/form-templates`. Không có tuyến trực tiếp `/api/v1/form-templates` trong cấu
    hình hiện tại.

- **Method & Đường dẫn:** `ANY /api/ai-ocr/{**}`
  - **Service đích:** AIOCR
  - **Mục đích & Cách sử dụng:** Bỏ prefix `/api/ai-ocr`; API nội bộ vẫn yêu cầu service key. Không đưa key
    vào FE.

- **Method & Đường dẫn:** `ANY /api/application-workflow/{**}`
  - **Service đích:** ApplicationWorkflow
  - **Mục đích & Cách sử dụng:** Bỏ prefix tương ứng, ví dụ `/api/application-workflow/health`.

- **Method & Đường dẫn:** `ANY /api/analytics-system/{**}`
  - **Service đích:** Analytics
  - **Mục đích & Cách sử dụng:** Bỏ prefix tương ứng, ví dụ `/api/analytics-system/health`.

- **Method & Đường dẫn:** `ANY /api/iam/{**}`
  - **Service đích:** IAM
  - **Mục đích & Cách sử dụng:** Tuyến prefix cũ. Ưu tiên `/api/v1/auth/...` cho auth để trình duyệt gửi đúng
    cookie.

- **Method & Đường dẫn:** `ANY /api/procedure-catalog/{**}`
  - **Service đích:** Procedure
  - **Mục đích & Cách sử dụng:** Tuyến prefix thay thế, bỏ `/api/procedure-catalog` trước khi chuyển tiếp.


## Quy tắc cập nhật

Mỗi khi thêm, đổi hoặc xóa API, cập nhật **chính file này** trong cùng task. Xếp API vào đúng service/nhóm;
ghi quyền thật, mục đích, cách gọi, kết quả và trường hợp sai/cách khắc phục. Cập nhật DTO/ví dụ trong phụ lục
khi hợp đồng đổi. Không ghi tính năng hoặc quyền dự kiến thành chức năng đã có. Quy tắc duy trì tài liệu đã có
trong AGENTS.md.

---

# Phụ lục kỹ thuật — Cổng, DTO, JSON mẫu và cấu hình

Các mục 1–9 dưới đây là phần tra cứu chi tiết bổ trợ cho các nhóm API ở trên.

## 1. Địa chỉ và quy ước gọi API

### 1.1. Local Dev

Các cổng dưới đây lấy từ `Properties/launchSettings.json`, áp dụng khi chạy bằng launch profile tương ứng.
Docker/Azure dùng địa chỉ và port đã cấu hình cho môi trường đó.

- **Thành phần:** YARP Gateway
  - **Base URL trực tiếp:** `http://localhost:5000`
  - **Swagger UI khi bật môi trường Development:** Không có Swagger tổng hợp

- **Thành phần:** IAM
  - **Base URL trực tiếp:** `http://localhost:5001`
  - **Swagger UI khi bật môi trường Development:** `http://localhost:5001/swagger`

- **Thành phần:** Procedure Catalog
  - **Base URL trực tiếp:** `http://localhost:5002`
  - **Swagger UI khi bật môi trường Development:** `http://localhost:5002/swagger`

- **Thành phần:** Application Workflow
  - **Base URL trực tiếp:** `http://localhost:5003`
  - **Swagger UI khi bật môi trường Development:** `http://localhost:5003/swagger`

- **Thành phần:** Document Form
  - **Base URL trực tiếp:** `http://localhost:5004`
  - **Swagger UI khi bật môi trường Development:** `http://localhost:5004/swagger`

- **Thành phần:** AIOCR
  - **Base URL trực tiếp:** `http://localhost:5005`
  - **Swagger UI khi bật môi trường Development:** Chưa cấu hình

- **Thành phần:** Analytics System
  - **Base URL trực tiếp:** `http://localhost:5006`
  - **Swagger UI khi bật môi trường Development:** Chưa cấu hình


### 1.2. Gọi qua Gateway

- **Service:** IAM
  - **Đường dẫn qua Gateway:** Giữ nguyên `/api/v1/auth`, `/api/v1/users`, `/api/v1/accounts`, `/api/v1/rbac`
  - **Ví dụ:** `http://localhost:5000/api/v1/auth/login`

- **Service:** Procedure
  - **Đường dẫn qua Gateway:** Giữ nguyên `/api/v1/procedures` và `/api/v1/procedure-manager`
  - **Ví dụ:** `http://localhost:5000/api/v1/procedures?pageNumber=1`

- **Service:** Document Form
  - **Đường dẫn qua Gateway:** Thêm `/api/document-form` trước route service
  - **Ví dụ:** `http://localhost:5000/api/document-form/api/v1/form-templates`

- **Service:** AIOCR
  - **Đường dẫn qua Gateway:** Thêm `/api/ai-ocr` trước route service
  - **Ví dụ:** `/api/ai-ocr/internal/v1/procedure-extractions` — dành cho backend

- **Service:** Application Workflow
  - **Đường dẫn qua Gateway:** Thêm `/api/application-workflow`
  - **Ví dụ:** `/api/application-workflow/health`

- **Service:** Analytics
  - **Đường dẫn qua Gateway:** Thêm `/api/analytics-system`
  - **Ví dụ:** `/api/analytics-system/health`


Gateway cũng có prefix `/api/iam` và `/api/procedure-catalog`, được loại bỏ trước khi chuyển tiếp. **Với IAM,
dùng route chuẩn `/api/v1/auth/...` **, vì cookie refresh có Path `/api/v1/auth`; dùng prefix cũ có thể khiến
trình duyệt không gửi cookie đến route refresh. Gateway hiện không có route trực tiếp `/api/v1/form-templates`
.

### 1.3. Quy ước

- Route trong các bảng bên dưới là route **tại service**, chưa có prefix Gateway.
- `{id}`, `{userId}`, `{templateId}` là UUID; `{roleId}`, `{permissionId}` là số nguyên. Thay cả dấu ngoặc
  bằng giá trị thật.
- JSON request dùng `Content-Type: application/json`. Upload dùng `multipart/form-data`, trường `file`; để
  trình duyệt/Postman tự tạo boundary.
- Endpoint yêu cầu đăng nhập: `Authorization: Bearer <accessToken>`. Swagger: đăng nhập trước, lấy
  `accessToken`, nhấn **Authorize** và nhập theo mô tả security scheme.
- Ngày thuần túy có dạng `YYYY-MM-DD`; thời điểm có dạng ISO 8601, ví dụ `2026-10-04T10:00:00Z`.
- `?` sau tên trường DTO trong tài liệu nghĩa là nullable/tùy chọn; không phải một phần tên JSON. IAM bỏ
  trường null khỏi response. FE không nên mặc định các service khác cũng làm như vậy.
- `204` không có JSON body. Các mã lỗi trong bảng là lỗi điển hình; endpoint được bảo vệ còn có `401/403`, và
  có thể gặp lỗi hạ tầng `500`.

## 2. IAM: đăng ký, đăng nhập và token

### 2.1. Danh mục xác thực

**Cả 4 API POST dưới đây đều cần header `X-CSRF-Protection: 1`.** “Public” chỉ có nghĩa không cần Bearer,
không miễn kiểm tra CSRF.

- **Method:** POST
  - **Route:** `/api/v1/auth/register`
  - **Quyền / Request:** Public; `{username,email,password,fullName}`
  - **Thành công:** `201 CurrentUserDto`, Location `/api/v1/users/me`
  - **Lỗi điển hình:** `400` dữ liệu sai; `409` trùng tài khoản

- **Method:** POST
  - **Route:** `/api/v1/auth/login`
  - **Quyền / Request:** Public; `{usernameOrEmail,password}`
  - **Thành công:** `200 BrowserAuthResponse` và Set-Cookie refresh
  - **Lỗi điển hình:** `401` thông tin sai/tài khoản không hợp lệ

- **Method:** POST
  - **Route:** `/api/v1/auth/refresh-token`
  - **Quyền / Request:** Public; **không body**, gửi cookie refresh
  - **Thành công:** `200 BrowserAuthResponse` và cookie mới
  - **Lỗi điển hình:** `401` thiếu/hết hạn/đã thu hồi token

- **Method:** POST
  - **Route:** `/api/v1/auth/revoke-token`
  - **Quyền / Request:** Bearer; **không body**, gửi cookie refresh
  - **Thành công:** `204`, thu hồi refresh và xóa cookie
  - **Lỗi điển hình:** `401/403`

- **Method:** GET
  - **Route:** `/api/v1/users/me`
  - **Quyền / Request:** Bearer + `iam.profile.read`; không body
  - **Thành công:** `200 CurrentUserDto`
  - **Lỗi điển hình:** `401/403`


`BrowserAuthResponse` gồm `accessToken`, `accessTokenExpiresAt`, `refreshTokenExpiresAt`, `tokenType`
(`Bearer`). **Không có refreshToken trong JSON**. Đăng ký tạo sẵn hồ sơ và gán `REGISTERED_CITIZEN`; không tự
đăng nhập.

`CurrentUserDto` gồm `id`, `username`, `email`, `profile?` (UserProfileDto bên dưới), `roles` (mảng tên
role), `permissions` (mảng mã quyền).

Validation đăng ký:

- `username`: bắt buộc, tối đa 100, chỉ chữ ASCII, số, `_`, `.`, `-`.
- `email`: bắt buộc, email hợp lệ, tối đa 255.
- `password`: ít nhất 8 ký tự, có chữ hoa và ký tự dấu câu/ký hiệu; tối đa **72 byte UTF-8**. Không có yêu
  cầu riêng bắt buộc chữ số trong validator hiện tại.
- `fullName`: bắt buộc, tối đa 255.

### 2.2. HttpOnly, CSRF và CORS

Cookie `refreshToken` có `HttpOnly=true`, Path `/api/v1/auth`, không đặt Domain. JavaScript không đọc cookie
này. Mặc định SameSite Strict; Secure được áp dụng trừ cấu hình cho phép HTTP localhost trong Development. Khi
FE/API khác site trên môi trường thật, cần cấu hình cookie/CORS tương ứng; không chỉ đổi URL trong FE là đủ.

Nếu request có `Origin`, IAM chấp nhận khi Origin trùng scheme/host hiện tại hoặc nằm trong AllowedOrigins.
Header CSRF vẫn bắt buộc kể cả không có Origin. Forwarded Headers giúp nhận đúng HTTPS/host bên ngoài reverse
proxy. Gặp `403 iam.csrf_rejected`: kiểm tra custom header, Origin, CORS và forwarded host/proto.

Ví dụ FE (biến đăng nhập do người dùng nhập, không hardcode tài khoản):

```javascript
const apiBase = 'http://localhost:5000';
const response = await fetch(`${apiBase}/api/v1/auth/login`, {
  method: 'POST',
  credentials: 'include',
  headers: { 'Content-Type': 'application/json', 'X-CSRF-Protection': '1' },
  body: JSON.stringify({ usernameOrEmail, password })
});
if (!response.ok) throw await response.json();
const auth = await response.json();
const me = await fetch(`${apiBase}/api/v1/users/me`, {
  headers: { Authorization: `Bearer ${auth.accessToken}` }
});

// Khi cần refresh: không truyền accessToken/refreshToken vào JSON.
const renewed = await fetch(`${apiBase}/api/v1/auth/refresh-token`, {
  method: 'POST', credentials: 'include',
  headers: { 'X-CSRF-Protection': '1' }
});
```

FE dùng `credentials: 'include'` cho login/refresh/logout, giữ cùng hostname và base URL trong suốt phiên.
Refresh token xoay vòng một lần sử dụng: gom các request refresh đồng thời thành một lần gọi. Khi refresh thất
bại 401, quay về đăng nhập. Logout gửi Bearer và cookie, sau đó xóa access token phía FE; endpoint thu hồi
refresh hiện tại, không phải thao tác đăng xuất mọi thiết bị.

Ngoại lệ RBAC: PUT/DELETE user-role cho phép MANAGER cấp/gỡ riêng FRONT_DESK_OFFICER
cùng phường. Các thao tác tạo role, sửa quyền và xem audit vẫn chỉ dành cho Admin.
CurrentUserDto bổ sung wardId nullable; token/cookie không đổi. Phạm vi quản lý luôn đọc từ DB.

## 3. IAM: hồ sơ, tài khoản và RBAC

### 3.1. Hồ sơ cá nhân và quản trị hồ sơ

`ProfileInput` và `UserProfileDto` có cùng các trường:

```json
{
  "fullName": "Người dùng kiểm thử",
  "identityNumber": null,
  "phoneNumber": null,
  "dateOfBirth": "1995-01-01",
  "gender": null,
  "permanentAddress": null,
  "temporaryAddress": null
}
```

Tên bắt buộc/tối đa 255; số định danh tối đa 20 và duy nhất nếu có; điện thoại tối đa 20; giới tính tối đa 10;
địa chỉ tối đa 4000; ngày sinh không được ở tương lai. `PUT` thay toàn bộ hồ sơ: trường tùy chọn bỏ
qua/null/trắng được xóa về null.

- **Method:** GET
  - **Route:** `/api/v1/users/me/profile`
  - **Quyền / Request:** `iam.profile.read`; không body
  - **Thành công:** `200 UserProfileDto`
  - **Lỗi nghiệp vụ:** `404` chưa có hồ sơ

- **Method:** POST
  - **Route:** `/api/v1/users/me/profile`
  - **Quyền / Request:** `iam.profile.write`; ProfileInput
  - **Thành công:** `201 UserProfileDto`
  - **Lỗi nghiệp vụ:** `400/409`

- **Method:** PUT
  - **Route:** `/api/v1/users/me/profile`
  - **Quyền / Request:** `iam.profile.write`; ProfileInput
  - **Thành công:** `200 UserProfileDto`
  - **Lỗi nghiệp vụ:** `400/404/409`

- **Method:** DELETE
  - **Route:** `/api/v1/users/me/profile`
  - **Quyền / Request:** `iam.profile.write`; không body
  - **Thành công:** `204`
  - **Lỗi nghiệp vụ:** `404/409`

- **Method:** GET
  - **Route:** `/api/v1/users/{userId}/profile`
  - **Quyền / Request:** AccountManagement, đúng phạm vi; không body
  - **Thành công:** `200 UserProfileDto`
  - **Lỗi nghiệp vụ:** `404`

- **Method:** POST
  - **Route:** `/api/v1/users/{userId}/profile`
  - **Quyền / Request:** AccountManagement, đúng phạm vi; ProfileInput
  - **Thành công:** `201 UserProfileDto`
  - **Lỗi nghiệp vụ:** `400/404/409`

- **Method:** PUT
  - **Route:** `/api/v1/users/{userId}/profile`
  - **Quyền / Request:** AccountManagement, đúng phạm vi; ProfileInput
  - **Thành công:** `200 UserProfileDto`
  - **Lỗi nghiệp vụ:** `400/404/409`

- **Method:** DELETE
  - **Route:** `/api/v1/users/{userId}/profile`
  - **Quyền / Request:** AccountManagement, đúng phạm vi; không body
  - **Thành công:** `204`
  - **Lỗi nghiệp vụ:** `404/409`


Đăng ký đã tạo hồ sơ nên POST hồ sơ ngay sau đăng ký sẽ xung đột; dùng PUT để sửa. Xóa hồ sơ không xóa tài
khoản.

### 3.2. Quản lý tài khoản

Cả 3 endpoint cần AccountManagement: IT_ADMIN + iam.manage quản lý toàn hệ thống; MANAGER chỉ quản lý Front Desk cùng phường.

- **Method:** GET
  - **Route:** `/api/v1/accounts`
  - **Request / Công dụng:** Query `page=1&pageSize=20`; danh sách tài khoản
  - **Thành công:** `200 AccountPage`
  - **Lỗi nghiệp vụ:** `400`

- **Method:** GET
  - **Route:** `/api/v1/accounts/{userId}`
  - **Request / Công dụng:** Không body; xem một tài khoản
  - **Thành công:** `200 AccountDto`
  - **Lỗi nghiệp vụ:** `404`

- **Method:** PUT
  - **Route:** `/api/v1/accounts/{userId}/status`
  - **Request / Công dụng:** `{ "isActive": false }` khóa; true mở lại
  - **Thành công:** `204`
  - **Lỗi nghiệp vụ:** `400/404/409`


`AccountDto`: `id, username, email, isActive, createdAt, wardId?`.
`AccountPage`: `{items: AccountDto[], page, pageSize, total}`; pageSize 1–100.

Không được tự khóa tài khoản đang dùng hoặc khóa IT_ADMIN hoạt động cuối cùng. Khóa tài khoản thu hồi refresh
token; mở lại không khôi phục các refresh token đã thu hồi. Không có ngày hết hạn khóa trong request này.

### 3.3. Quản lý RBAC

Các API RBAC cần tài khoản hiện tại còn hoạt động, có role **IT_ADMIN** và quyền **iam.manage** theo dữ liệu
IAM.

- **Method:** GET
  - **Route:** `/api/v1/rbac/roles`
  - **Request / Công dụng:** Query `page=1&pageSize=20`
  - **Thành công:** `200 RbacPage<RoleDto>`
  - **Lỗi nghiệp vụ:** `400`

- **Method:** GET
  - **Route:** `/api/v1/rbac/roles/{roleId}`
  - **Request / Công dụng:** Xem role
  - **Thành công:** `200 RoleDto`
  - **Lỗi nghiệp vụ:** `404`

- **Method:** POST
  - **Route:** `/api/v1/rbac/roles`
  - **Request / Công dụng:** RoleInput; tạo role tùy chỉnh
  - **Thành công:** `201 RoleDto`
  - **Lỗi nghiệp vụ:** `400/409`

- **Method:** PUT
  - **Route:** `/api/v1/rbac/roles/{roleId}`
  - **Request / Công dụng:** RoleInput; sửa role
  - **Thành công:** `200 RoleDto`
  - **Lỗi nghiệp vụ:** `400/404/409`

- **Method:** DELETE
  - **Route:** `/api/v1/rbac/roles/{roleId}`
  - **Request / Công dụng:** Xóa role tùy chỉnh
  - **Thành công:** `204`
  - **Lỗi nghiệp vụ:** `404/409`

- **Method:** GET
  - **Route:** `/api/v1/rbac/permissions`
  - **Request / Công dụng:** Danh sách quyền có sẵn
  - **Thành công:** `200 PermissionDto[]`
  - **Lỗi nghiệp vụ:** —

- **Method:** GET
  - **Route:** `/api/v1/rbac/roles/{roleId}/permissions`
  - **Request / Công dụng:** Quyền của role
  - **Thành công:** `200 PermissionDto[]`
  - **Lỗi nghiệp vụ:** `404`

- **Method:** PUT
  - **Route:** `/api/v1/rbac/roles/{roleId}/permissions/{permissionId}`
  - **Request / Công dụng:** Không body; gán quyền
  - **Thành công:** `204`
  - **Lỗi nghiệp vụ:** `404/409`

- **Method:** DELETE
  - **Route:** `/api/v1/rbac/roles/{roleId}/permissions/{permissionId}`
  - **Request / Công dụng:** Không body; gỡ quyền
  - **Thành công:** `204`
  - **Lỗi nghiệp vụ:** `404/409`

- **Method:** GET
  - **Route:** `/api/v1/rbac/users/{userId}/roles`
  - **Request / Công dụng:** Role của tài khoản
  - **Thành công:** `200 RoleDto[]`
  - **Lỗi nghiệp vụ:** `404`

- **Method:** PUT
  - **Route:** `/api/v1/rbac/users/{userId}/roles/{roleId}`
  - **Request / Công dụng:** Không body; gán role
  - **Thành công:** `204`
  - **Lỗi nghiệp vụ:** `404/409`

- **Method:** DELETE
  - **Route:** `/api/v1/rbac/users/{userId}/roles/{roleId}`
  - **Request / Công dụng:** Không body; gỡ role
  - **Thành công:** `204`
  - **Lỗi nghiệp vụ:** `404/409`

- **Method:** GET
  - **Route:** `/api/v1/rbac/audit-logs`
  - **Request / Công dụng:** Query `page=1&pageSize=20`; lịch sử thao tác
  - **Thành công:** `200 RbacPage<AuditDto>`
  - **Lỗi nghiệp vụ:** `400`


- RoleInput: `{ "roleName": "CUSTOM_OFFICER", "description": "Vai trò kiểm thử" }`. Tên tối đa 50, bắt đầu
  bằng chữ ASCII, chỉ chữ/số/underscore; chuẩn hóa hoa. Description tùy chọn tối đa 2000.
- RoleDto: `id, roleName, description?, isSystem, permissions: PermissionDto[]`.
- PermissionDto: `id, permissionCode, permissionName, module`.
- RbacPage: `items, page, pageSize, total`; pageSize 1–100.
- AuditDto: `id, actorUserId, action, targetUserId?, roleId?, permissionId?, details, createdAt`; `details`
  là **chuỗi JSON**, không phải object trực tiếp.

Năm role hệ thống: `REGISTERED_CITIZEN`, `FRONT_DESK_OFFICER`, `MANAGER`, `PROCEDURE_MANAGER`, `IT_ADMIN`
. Không đổi tên/xóa role hệ thống. Xóa role tùy chỉnh cần gỡ các liên kết trước. Không gỡ `iam.manage` khỏi
IT_ADMIN hoặc làm mất IT_ADMIN hoạt động cuối cùng. Gán lại liên kết đã có không tạo bản sao; gỡ liên kết
không có có thể trả 204 khi các đối tượng vẫn tồn tại.

Luồng cấp quyền: tài khoản đăng ký → IT_ADMIN lấy userId, roleId từ API danh sách → PUT gán role → tài khoản
nhận access token mới để dùng quyền ở service khác. IAM kiểm tra quyền hiện tại trong DB; Procedure dùng role
trong JWT, nên token cũ có thể chưa phản ánh thay đổi role. Chưa có API tạo/xóa Permission tùy ý hoặc API
bootstrap IT_ADMIN đầu tiên.

## 4. Procedure: tra cứu và quản trị thủ tục

### 4.1. Danh mục endpoint

Quyền **ProcedureManager** trong bảng nghĩa là Bearer chứa `PROCEDURE_MANAGER` hoặc `IT_ADMIN`. Role
`MANAGER` đơn thuần không đáp ứng policy này.

- **Method:** GET
  - **Route:** `/api/v1/procedures`
  - **Quyền / Request:** Public; bộ lọc và phân trang bên dưới
  - **Thành công:** `200 PagedResult<ProcedureSummaryDto>`
  - **Lỗi nghiệp vụ:** `400`

- **Method:** GET
  - **Route:** `/api/v1/procedures/{id}`
  - **Quyền / Request:** Public; chỉ thủ tục active
  - **Thành công:** `200 ProcedureDetailDto`
  - **Lỗi nghiệp vụ:** `404` nếu thiếu/inactive

- **Method:** GET
  - **Route:** `/api/v1/procedures/{id}/source`
  - **Quyền / Request:** Public; lấy link PDF gốc từ bản nháp đã xuất bản
  - **Thành công:** `200 {url,expiresInSeconds}`
  - **Lỗi nghiệp vụ:** `404/503`

- **Method:** GET
  - **Route:** `/api/v1/procedure-manager/procedures`
  - **Quyền / Request:** ProcedureManager; bộ lọc quản trị
  - **Thành công:** `200 PagedResult<ProcedureManagerSummaryDto>`
  - **Lỗi nghiệp vụ:** `400`

- **Method:** POST
  - **Route:** `/api/v1/procedure-manager/procedures`
  - **Quyền / Request:** ProcedureManager; ProcedureInput
  - **Thành công:** `201 ProcedureDetailDto`
  - **Lỗi nghiệp vụ:** `400/409`

- **Method:** PUT
  - **Route:** `/api/v1/procedure-manager/procedures/{id}`
  - **Quyền / Request:** ProcedureManager; UpdateProcedureInput
  - **Thành công:** `200 ProcedureDetailDto`
  - **Lỗi nghiệp vụ:** `400/404/409`

- **Method:** PATCH
  - **Route:** `/api/v1/procedure-manager/procedures/{id}/status`
  - **Quyền / Request:** ProcedureManager; `{isActive,reason?}`
  - **Thành công:** `200 ProcedureStatusDto`
  - **Lỗi nghiệp vụ:** `400/404`

- **Method:** GET
  - **Route:** `/api/v1/procedure-manager/procedures/{id}/versions`
  - **Quyền / Request:** ProcedureManager; không body
  - **Thành công:** `200 ProcedureVersionDto[]`
  - **Lỗi nghiệp vụ:** `404`

- **Method:** POST
  - **Route:** `/api/v1/procedure-manager/procedures/publish`
  - **Quyền / Request:** ProcedureManager; ReviewedProcedureInput
  - **Thành công:** `200 ProcedureDetailDto` khi thêm hoặc cập nhật
  - **Lỗi nghiệp vụ:** `400/409`


### 4.2. Tìm kiếm và phân trang

- **Query parameter:** `keyword`
  - **Mặc định / Ý nghĩa:** Tùy chọn, tối đa 255; tìm mã/tên, hỗ trợ không phân biệt hoa thường và dấu

- **Query parameter:** `categoryId`
  - **Mặc định / Ý nghĩa:** Tùy chọn; số nguyên dương

- **Query parameter:** `levelOfImplementation`
  - **Mặc định / Ý nghĩa:** Tùy chọn, tối đa 50; lọc cấp thực hiện. Không truyền thì ưu tiên cấp Xã/Phường,
    **không loại các cấp khác**

- **Query parameter:** `pageNumber`
  - **Mặc định / Ý nghĩa:** 1

- **Query parameter:** `pageSize`
  - **Mặc định / Ý nghĩa:** 10; tối đa 50 public, 100 manager

- **Query parameter:** `sortBy`
  - **Mặc định / Ý nghĩa:** `Title`; nhận `Title`, `ProcedureCode`, `UpdatedAt`, `CreatedAt`,
    `LevelOfImplementation`

- **Query parameter:** `isAscending`
  - **Mặc định / Ý nghĩa:** true

- **Query parameter:** `isActive`
  - **Mặc định / Ý nghĩa:** Chỉ manager: true/false; bỏ qua để lấy cả hai. Public luôn ép true

- **Query parameter:** `page`, `search`
  - **Mặc định / Ý nghĩa:** Alias tương thích; page ưu tiên hơn pageNumber; search dùng khi keyword không được
    truyền


Ví dụ public: `/api/v1/procedures?keyword=ket%20hon&pageNumber=1&pageSize=10`.
Ví dụ quản trị thủ tục đã tắt: `/api/v1/procedure-manager/procedures?isActive=false&pageNumber=1&pageSize=20`.

PagedResult có cấu trúc:

```json
{
  "items": [],
  "currentPage": 1,
  "pageSize": 10,
  "totalCount": 0,
  "totalPages": 0,
  "hasPrevious": false,
  "hasNext": false
}
```

ProcedureSummaryDto:
`id, procedureCode, title, categoryName, levelOfImplementation, feeSummary, processingTimeSummary, originalPdfUrl?, updatedAt`
.
ProcedureManagerSummaryDto bổ sung `isActive, versionCount, createdAt`. Danh sách không tải
ContentPayload/Checklist/FormDefinitions; dùng API chi tiết khi người dùng mở một thủ tục.

### 4.3. Payload tạo/cập nhật/xuất bản

Ví dụ dữ liệu **minh họa**, không đại diện quy định pháp luật. Thay categoryId bằng danh mục thực tế có trong
DB:

```json
{
  "categoryId": 1,
  "procedureCode": "DEMO.001",
  "title": "Thủ tục minh họa để kiểm thử",
  "issuingAuthority": "Cơ quan ban hành minh họa",
  "executingAgency": "Cơ quan tiếp nhận minh họa",
  "levelOfImplementation": "Cấp Xã",
  "targetAudience": "Công dân Việt Nam",
  "feeSummary": "Theo văn bản gốc",
  "processingTimeSummary": "Theo văn bản gốc",
  "originalPdfUrl": null,
  "pdfFileName": null,
  "contentPayload": {
    "decisionNumber": "DEMO/QD",
    "receivingAddress": "Địa điểm tiếp nhận minh họa",
    "submissionMethods": [{
      "methodName": "Trực tiếp", "feeAmount": 0, "feeUnit": "VND",
      "estimatedDays": 1, "note": "Số liệu kiểm thử"
    }],
    "legalReferences": [{
      "documentNumber": "DEMO/QD", "documentName": "Văn bản minh họa",
      "issueDate": "2026-01-01", "authority": "Cơ quan minh họa"
    }],
    "results": ["Kết quả minh họa"],
    "cases": [{
      "caseCode": "CASE_01", "caseName": "Trường hợp thông thường",
      "steps": [{
        "stepOrder": 1, "stepName": "Nộp hồ sơ", "executor": "Công dân",
        "actionDetails": "Chuẩn bị và gửi các giấy tờ theo danh sách."
      }]
    }]
  },
  "checklistSchema": [{
    "checklistId": "DOC_01", "caseCode": "CASE_01", "submissionType": "NOP",
    "itemName": "Tờ khai minh họa", "documentCopyType": "ORIGINAL", "copyRequirements": [{ "documentCopyType": "ORIGINAL", "quantity": 1 }],
    "quantity": 1, "conditionNote": null, "isMandatory": true
  }],
  "formDefinitions": [{
    "formTemplateId": null, "caseCode": "CASE_01", "formCode": "DEMO_FORM",
    "formName": "Tờ khai minh họa", "formType": "DOCX_TEMPLATE",
    "quantity": 1, "isMandatory": true
  }]
}
```

**Giấy tờ chung và giấy tờ theo trường hợp (WF-CASE-01).** Thủ tục có giấy tờ mọi người đều nộp và giấy tờ riêng từng trường hợp:
- khai báo các trường hợp trong `contentPayload.cases`;
- để `caseCode: null` cho giấy tờ chung;
- gắn `caseCode` cho giấy tờ riêng. Ví dụ: `DOC_01..05` có `caseCode: null`; `A_01`, `A_02` có `caseCode: "TH-1"`; `B_01..03` có `caseCode: "TH-2"`.

Người dân tạo hồ sơ với `caseCode: "TH-1"` thì nhận 7 giấy tờ (5 chung + 2 của TH-1), không phải nộp giấy tờ của TH-2. Thủ tục có từ 2 trường hợp trở lên thì FE phải cho người dân chọn trường hợp trước khi tạo hồ sơ, nếu không Backend trả 400 `application.invalid_case`. Chưa đổi được trường hợp sau khi tạo; chọn sai thì hủy hồ sơ nháp và tạo lại.

AI bóc tách PDF: giấy tờ chung để `caseCode` null. Dòng giấy tờ tự ghi điều kiện ("(i) Trường hợp ủy quyền…") được đặt không bắt buộc và có cảnh báo để Quản lý thủ tục quyết định tách thành trường hợp riêng.

Đây là cấu trúc ProcedureInput/ReviewedProcedureInput. Khi PUT cập nhật, gửi toàn bộ dữ liệu mới, bổ sung **ở
cấp ngoài cùng** `decisionNumber` và `effectiveDate`, ví dụ `"effectiveDate": "2026-10-04"`. EffectiveDate
ghi metadata phiên bản, không tự lên lịch xuất bản.

Các giới hạn chính:

- categoryId phải tồn tại; procedureCode bắt buộc/tối đa 100 (50 trước 10/11/2026), duy nhất; title bắt buộc, tối đa 1.000 (500 trước 10/11/2026; bỏ tối thiểu 10 ký tự từ 09/11/2026). Giới hạn mới và các trường mới: xem mục "BE-H" ngay dưới danh sách này.
- **Từ 09/11/2026 (PROC-01b):** chỉ 3 trường trên là bắt buộc. `levelOfImplementation`, `targetAudience`, `feeSummary`, `processingTimeSummary`, `issuingAuthority`, `executingAgency`, `contentPayload` và các danh sách trong đó, `checklistSchema`, `formDefinitions` đều được gửi `null` hoặc bỏ trống. Response có thể trả `null` ở các trường chuỗi này; `contentPayload` luôn là object với các mảng (có thể rỗng). FE hiển thị "Chưa cập nhật" hoặc ẩn dòng khi gặp null. Áp dụng cả bản nháp khi xuất bản.
- **Từ 09/11/2026 (PROC-02a) — nhiều loại bản:** mỗi dòng `checklistSchema` có thêm `copyRequirements` (mảng `{ documentCopyType, quantity }`, tối đa 3, mỗi loại một dòng). Ví dụ "01 bản chính và 01 bản sao": `[{"documentCopyType":"ORIGINAL","quantity":1},{"documentCopyType":"REGULAR_COPY","quantity":1}]`. BE tự đặt `documentCopyType = null` và `quantity = 2`. Gửi kiểu cũ (một `documentCopyType` + `quantity`) vẫn được; response luôn có `copyRequirements` khi có loại bản. Trường hợp (`contentPayload.cases`) cần `caseCode` + `caseName`; `steps` được bỏ trống.
- **Từ 10/11/2026 (PROC-02b):** khi gửi `copyRequirements` thì bỏ trống `documentCopyType`/`quantity` (hoặc gửi đúng giá trị suy ra: 1 dòng → loại và số lượng của dòng đó; nhiều dòng → `documentCopyType: null`, `quantity` = tổng). Gửi giá trị khác → 400 `validation.failed` ở `checklistSchema[i].copyRequirements`, không còn âm thầm bỏ thay đổi. Gửi lại nguyên dòng đọc từ GET là hợp lệ. Form cũ chỉ có một ô loại bản + số lượng: khi lưu phải xóa `copyRequirements` khỏi dòng (hoặc cập nhật nó theo ô mới), nếu không sẽ gặp 400 này.
- issuingAuthority, executingAgency, targetAudience, feeSummary, processingTimeSummary tối đa 10.000 (trước 10/11/2026: 255); levelOfImplementation 255 (trước: 50). feeSummary/processingTimeSummary được để trống nếu có submissionMethods — BE tự sinh (PROC-01a, PROC-05b). Gửi đầy đủ các trường bắt buộc khi xuất bản.
- originalPdfUrl nullable, HTTPS URL tuyệt đối không có userinfo, tối đa 500; pdfFileName nullable/tối đa 255.
  URL lưu không mặc nhiên là URL công khai tải được. Từ 10/11/2026 (PROC-01c) PUT và publish đè thủ tục đã có
  mà gửi `originalPdfUrl: null` thì giữ PDF hiện tại; tạo mới và rollback vẫn lưu đúng giá trị gửi/snapshot.
- ContentPayload gồm decisionNumber, receivingAddress, submissionMethods, legalReferences, results, cases. Mỗi
  case có nhiều steps; không cần ép mọi thủ tục vào một trường hợp duy nhất.
- feeAmount/estimatedDays được null từ 10/11/2026, có gửi thì không âm; stepOrder không âm (0/không gửi → BE tự đánh số). Checklist/form quantity dương.
- submissionType: `NOP` hoặc `XUAT_TRINH`; documentCopyType: `ORIGINAL`, `CERTIFIED_COPY`, `REGULAR_COPY`, `OTHER` (từ 10/11/2026) hoặc null.
- formType: `ONLINE_INTERACTIVE` hoặc `DOCX_TEMPLATE`. formTemplateId là ID tham chiếu Document Form, không
  phải khóa ngoại xuyên database.

#### BE-H (10/11/2026) — Mô hình thủ tục đủ linh hoạt cho mọi thủ tục trên Cổng DVC

**Mục đích:** Procedure Manager nhập tay được bất kỳ thủ tục nào, đầy đủ như bản "Chi tiết thủ tục hành chính" của Cổng
Dịch vụ công Quốc gia. Áp dụng cho POST/PUT thủ tục, publish, xuất bản bản nháp và PUT checklist. Mọi trường mới đều
**tuỳ chọn**; thủ tục và FE cũ chạy như trước. Trường mới có giá trị null **không xuất hiện** trong JSON trả về — FE coi
"thiếu trường" là null.

**Trần độ dài (chốt):**

| Trường | Tối đa |
|---|---|
| `title` | 1.000 |
| `procedureCode` | 100 |
| `levelOfImplementation`, `decisionNumber` (payload, PUT, rollback, PUT checklist) | 255 |
| Trường một dòng: `issuingAuthority`, `executingAgency`, `targetAudience`, `feeSummary`, `processingTimeSummary`, `itemName`, `quantityText`, `formName`, `caseName`, `methodName`, `feeText`, `processingTime.text`, `procedureType`, mỗi phần tử danh sách | 10.000 |
| `requirements`, `description`, `stepsText`, nội dung bước, `additionalSections[].content`, `note`, `conditionNote` | không giới hạn từng trường |
| Tổng `contentPayload` + `checklistSchema` + `formDefinitions` (JSON) | 500.000 |
| Danh sách (`levels`, các loại cơ quan, `keywords`, `receivingAddresses`, `resultDetails`) | 100 phần tử |
| `fees` mỗi cách nộp / `formCodes` mỗi giấy tờ / `additionalSections` | 100 / 20 / 50 (tiêu đề ≤ 255) |

Vượt trần → 400 `validation.failed`, `errors` nêu trường (ví dụ `contentPayload` khi tổng quá 500.000). PUT checklist nhận body tới 4 MB.

**Trường mới trong `contentPayload`:**

```json
{
  "procedureType": "TTHC được luật giao quy định chi tiết",
  "levels": ["Cấp Tỉnh", "Cấp Xã"],
  "competentAuthorities": ["Ủy ban nhân dân cấp tỉnh"],
  "executingAgencies": ["Văn phòng đăng ký đất đai"],
  "authorizedAgencies": [],
  "coordinatingAgencies": ["Cơ quan thuế", "Phòng Tài nguyên và Môi trường"],
  "requirements": "Điều kiện 1...\nĐiều kiện 2...",
  "receivingAddresses": ["Bộ phận Một cửa ..."],
  "resultDetails": [{ "name": "Giấy chứng nhận ...", "code": "KQ.H17.000312", "validity": "Không thời hạn", "note": null }],
  "keywords": ["đất đai", "giấy chứng nhận"],
  "description": "...",
  "stepsText": "Bước 1: ...\nBước 2: ...",
  "commonSteps": [{ "stepName": "Nộp hồ sơ", "actionDetails": "..." }],
  "additionalSections": [{ "title": "Lưu ý", "content": "..." }],
  "submissionMethods": [{
    "methodName": "Trực tiếp", "caseCode": null, "feeAmount": null, "feeUnit": "VND", "estimatedDays": null,
    "fees": [
      { "kind": "LE_PHI", "amount": 0, "description": "Hộ gia đình, cá nhân" },
      { "kind": "PHI", "amount": 500000, "unit": "VND", "description": "Tổ chức" },
      { "kind": "PHI", "percent": 0.5, "description": "Trên giá trị chuyển nhượng" }
    ],
    "feeText": null,
    "processingTime": { "value": 57, "unit": "WORKING_DAY", "text": null },
    "note": "..."
  }]
}
```

- `fees[]`: `kind` `PHI` | `LE_PHI` | null; `amount` ≥ 0 hoặc null; `percent` 0–100 hoặc null; `unit` mặc định `VND`.
  Không tách được thì dùng `feeText` (nguyên văn, ví dụ "Theo quy định của Bộ Tài chính").
- `processingTime`: `unit` `WORKING_DAY` | `DAY` | `HOUR` | `MINUTE` | null; `text` nguyên văn ("Trong ngày", "Không quá 15 phút").
- **BE tự suy ra để chỗ đọc cũ không phải sửa:** có `fees` có số tiền → `feeAmount` = mức nhỏ nhất (ví trên: 0);
  `processingTime` đơn vị ngày → `estimatedDays` = `value`; trường cũ trống thì `levelOfImplementation` = `levels` nối ", ",
  `issuingAuthority` = `competentAuthorities` nối "; ", `executingAgency` = `executingAgencies` nối "; ",
  `receivingAddress` = `receivingAddresses` nối "; "; có `resultDetails` thì `results` = danh sách `name`.
- **Tóm tắt tự sinh** (khi `feeSummary`/`processingTimeSummary` để trống): mỗi cách nộp ưu tiên `feeText` /
  `processingTime.text`, rồi `fees` / `processingTime`, rồi `feeAmount` / `estimatedDays`. Ví trên → `feeSummary` =
  `"0 – 500.000 VND; 0,5%"`, `processingTimeSummary` = `"57 ngày làm việc"`. Chỉ có `feeText` → tóm tắt = nguyên văn.
- `commonSteps` / `cases[].steps`: mỗi bước chỉ cần `stepName` **hoặc** `actionDetails`; `stepOrder` không gửi thì BE đánh 1, 2, 3...
- `keywords`: tham số `keyword` của API danh sách (công khai và quản trị) tìm cả trong từ khóa. Lọc `levelOfImplementation`
  khớp một cấp trong danh sách "Cấp Tỉnh, Cấp Xã".

**Trường mới trong `checklistSchema[]`:**

```json
{ "checklistId": "GT01", "itemName": "Đơn đăng ký biến động đất đai... (tới 10.000 ký tự)",
  "documentCopyType": "OTHER", "quantityText": "01 bản chính và 01 bản sao có chứng thực",
  "note": "Trường hợp ủy quyền thì kèm giấy ủy quyền", "formCodes": ["M25"] }
```

- `documentCopyType: "OTHER"` dùng cho bản chụp, bản điện tử, bản dịch...; Workflow không ràng buộc loại bản khi đối chiếu.
- `formCodes`: mã các `formDefinitions[].formCode` gắn với giấy tờ (cột "Mẫu đơn, tờ khai" của Cổng). Mẫu phải dùng chung
  (`caseCode` null) hoặc cùng `caseCode` với giấy tờ; sai → 400 với thông báo "Giấy tờ 'GT01' gắn biểu mẫu 'X' không có
  trong formDefinitions...". Khi người dân tạo hồ sơ, mẫu được tham chiếu gắn vào dòng giấy tờ đó, không sinh dòng lặp.
- Căn cứ pháp lý (`legalReferences`): **từ 23/11/2026 (PROC-LEGAL-01)** mỗi dòng có 4 trường theo bảng 4 cột của Cổng DVC: `documentNumber` (Số ký hiệu, ≤ 255), `documentName` (Trích yếu / Tên văn bản), `issueDate` (Ngày ban hành, `yyyy-MM-dd`), `authority` (Cơ quan ban hành). **Cả 4 trường đều được `null`** khi nguồn không ghi, nhưng mỗi dòng phải có `documentNumber` hoặc `documentName` (sai → 400 `ContentPayload.LegalReferences`). Chuỗi rỗng/khoảng trắng được lưu thành `null`. Bảng 2 cột (Tên văn bản, Mã văn bản) gửi `documentName` + `documentNumber`, hai trường còn lại `null`. FE hiển thị: có dòng nào có `issueDate` hoặc `authority` thì dùng bảng 4 cột (ô trống để trống), ngược lại bảng 2 cột. Không cần migration (dữ liệu JSONB); dữ liệu cũ giữ nguyên.

**Lỗi thường gặp:** 400 `validation.failed` khi vượt trần, `formCodes` sai mã, `unit`/`kind` ngoài danh sách, số âm, bước
không có tên lẫn nội dung, mục mở rộng thiếu tiêu đề. Sửa đúng trường trong `errors` rồi gửi lại.

**Hồ sơ (Workflow) — `GET /api/v1/applications/{id}` và các API cán bộ:** mỗi phần tử `checklists[]` thêm
`quantityText`, `itemNote`, `forms[]` (`formCode`, `formName`, `formTemplateId`, `isMandatory`). FE hiện nút "Tải mẫu /
Điền tờ khai" theo `forms[]` ngay trên dòng giấy tờ. Dòng có nhiều mẫu: điền **một** mẫu bất kỳ trong `forms[]` là đủ.
Hồ sơ tạo trước khi deploy bản này có `forms` null — dùng `formTemplateId` như cũ.

ProcedureDetailDto gồm toàn bộ trường dữ liệu trên và `id, categoryName, isActive, createdAt, updatedAt`.
ProcedureStatusDto: `id, isActive, reason?, updatedAt`.
ProcedureVersionDto:
`id, versionNumber, decisionNumber?, effectiveDate, snapshotData, createdAt, originalPdfUrl?, pdfFileName?`;
snapshotData là **object JSON**. Danh sách version trả thứ tự phiên bản giảm dần.

### 4.4. Chọn API phù hợp

- **POST tạo**: yêu cầu mã chưa có, tạo active và version 1; trùng mã trả lỗi.
- **PUT cập nhật**: cập nhật theo ID; lưu snapshot trạng thái trước sửa vào version tiếp theo. Version 1 là
  trạng thái khởi tạo nên snapshot version 2 sau lần sửa đầu có thể giống version 1.
- **POST publish**: upsert theo procedureCode, thêm mới hoặc lưu snapshot cũ rồi cập nhật trong transaction.
  Thủ tục đã có giữ trạng thái active/inactive hiện tại; dùng PATCH status nếu cần mở lại. Gọi lặp có thể sinh
  thêm version, không coi API này là idempotent.
- **PATCH status**: bật/tắt tiếp nhận bằng isActive; reason tùy chọn. Không xóa dữ liệu.
- **Nguồn PDF public**: trả SAS URL có thời hạn 600 giây, chỉ khi thủ tục active và có bản nháp Published khớp
  nguồn PDF hiện tại. PDF nhập tay chỉ có URL mà không có bản nháp tương ứng có thể trả 404. SAS đã cấp còn
  hiệu lực đến lúc hết hạn.

Hiện chưa có DELETE thủ tục. Đã bổ sung CRUD lĩnh vực và GET chi tiết quản trị (API 66, 68–70). Không dùng
public detail để xem thủ tục inactive vì sẽ nhận 404.

## 5. Procedure: PDF, bản nháp và đối soát

Các endpoint draft yêu cầu ProcedureManager; DELETE mới xem API 67, nguồn PDF lịch sử xem API 73. Backend cung cấp dữ liệu cho màn hình đối soát; không có màn
hình FE Split-view trong backend.

- **Method:** POST
  - **Route:** `/api/v1/procedure-manager/drafts/extract-preview`
  - **Request / Công dụng:** Multipart `file`; đọc thử PDF, không lưu DB/Blob
  - **Thành công:** `200 ExtractionResult`
  - **Lỗi điển hình:** `400/413/502/503/504`

- **Method:** POST
  - **Route:** `/api/v1/procedure-manager/drafts`
  - **Request / Công dụng:** Multipart `file`; lưu PDF và tạo draft
  - **Thành công:** `202 DraftDto`, Location tới draft
  - **Lỗi điển hình:** `400/413/503`

- **Method:** GET
  - **Route:** `/api/v1/procedure-manager/drafts`
  - **Request / Công dụng:** Query `page=1&pageSize=10`
  - **Thành công:** `200 DraftSummaryDto[]`
  - **Lỗi điển hình:** `400`

- **Method:** GET
  - **Route:** `/api/v1/procedure-manager/drafts/{id}`
  - **Request / Công dụng:** Lấy dữ liệu đối soát
  - **Thành công:** `200 DraftDto`
  - **Lỗi điển hình:** `404`

- **Method:** PUT
  - **Route:** `/api/v1/procedure-manager/drafts/{id}`
  - **Request / Công dụng:** `{revision,payload}`; lưu phần đã chỉnh sửa
  - **Thành công:** `200 DraftDto`
  - **Lỗi điển hình:** `400/404/409`

- **Method:** POST
  - **Route:** `/api/v1/procedure-manager/drafts/{id}/retry`
  - **Request / Công dụng:** `{revision}`; chạy lại draft Failed
  - **Thành công:** `200 DraftDto`
  - **Lỗi điển hình:** `404/409/503`

- **Method:** POST
  - **Route:** `/api/v1/procedure-manager/drafts/{id}/publish`
  - **Request / Công dụng:** `{revision,confirmed:true}`
  - **Thành công:** `200 ProcedureDetailDto`
  - **Lỗi điển hình:** `400/404/409`

- **Method:** GET
  - **Route:** `/api/v1/procedure-manager/drafts/{id}/source`
  - **Request / Công dụng:** Link PDF phục vụ đối soát
  - **Thành công:** `200 {url,expiresInSeconds:600}`
  - **Lỗi điển hình:** `404/503`


PDF phải có đuôi .pdf và nội dung PDF hợp lệ, tối đa 20 MiB. Preview cần kết nối AIOCR nhưng không cần Blob;
upload draft cần Blob. Danh sách draft trả **mảng trực tiếp**, không có totalCount; pageSize tối đa 50.

### 5.1. DTO và trạng thái

- ExtractionResult: `payload` (object dữ liệu thủ tục gợi ý), `extractedText` (text gốc), `warnings` (mảng
  chuỗi).
- DraftDto:
  `id, status, pdfFileName, payload, warnings, extractedText, failureCode?, revision, publishedProcedureId?, createdAt, updatedAt`
  .
- DraftSummaryDto:
  `id, status, pdfFileName, failureCode?, revision, publishedProcedureId?, createdAt, updatedAt`.
- status: `Queued` → `Processing` → `NeedsReview` hoặc `Failed`; sau xác nhận thành công là `Published`.
- revision là GUID kiểm soát sửa đồng thời. Luôn gửi revision mới nhất từ GET/PUT; gặp 409 cần tải lại và đối
  chiếu trước khi gửi tiếp.
- PUT payload có giới hạn 500.000 ký tự JSON và request tối đa 1 MiB. Có thể chỉnh draft NeedsReview/Failed;
  không sửa draft đang xử lý hoặc đã xuất bản.

### 5.2. Luồng đọc PDF thuận tiện

**Đọc thử không lưu:** chọn file → POST extract-preview → hiển thị extractedText và warnings → người dùng sửa
payload. Nếu AI tắt, vẫn có thể nhận text PDF nhưng payload chưa được điền tự động. Preview không sinh
draftId, không lưu PDF gốc.

**Lưu và xuất bản có PDF gốc:** POST drafts → lưu draftId → GET draft cho đến trạng thái cần đối soát → GET
source hiển thị PDF → PUT payload đã sửa kèm revision → POST draft publish kèm revision mới và confirmed=true.
Xuất bản cập nhật procedure/version và trạng thái draft trong transaction. PDF metadata được backend lấy từ
nguồn draft; không tin URL tùy ý FE gửi trong payload. Draft đã Published không xuất bản lần hai.

**Chế độ thủ công:** nếu `ProcedureDrafts:ExtractionEnabled=false`, upload đi vào NeedsReview với payload chờ
nhập tay. Có thể đọc thử PDF qua preview riêng rồi điền dữ liệu để đối soát. Chỉ có text không đồng nghĩa toàn
bộ trường nghiệp vụ đã được tự động điền chính xác.

**Chế độ tự động:** cấu hình AIOCR URL/service key và bật ExtractionEnabled. AIOCR ưu tiên trích chữ có sẵn
trong PDF; OCR chỉ dành cho trang scan/thiếu text khi được bật. AI ánh xạ text thành payload là bước riêng.
Người quản lý vẫn phải xem warnings và đối soát trước publish.

Ví dụ upload bằng FE:

```javascript
const data = new FormData();
data.append('file', selectedPdfFile);
const response = await fetch(`${apiBase}/api/v1/procedure-manager/drafts`, {
  method: 'POST',
  headers: { Authorization: `Bearer ${accessToken}` },
  body: data
});
if (!response.ok) throw await response.json();
const draft = await response.json();
// Giữ draft.id và draft.revision để gọi các bước đối soát tiếp theo.
```

FE không nhận hoặc gửi X-Service-Key. Không lưu SAS URL lâu dài; gọi lại source khi URL hết hạn.
Source/preview được trả với chỉ dẫn không cache.

## 6. Document Form: FE tích hợp editor DOCX

Base local qua Gateway: `http://localhost:5000/api/document-form`.
Swagger: `http://localhost:5000/api/document-form/swagger/index.html`.
Các route API bên dưới nối tiếp base bằng `/api/v1/...`.

Các bước FE dưới đây mô tả luồng DOCX; quyền GET mẫu hiện giới hạn PROCEDURE_MANAGER.
Không sử dụng token admin để chạy trên màn hình công dân.

1. **Admin / Quản lý mẫu:** POST tạo code/title → upload-docx multipart → GET chi tiết thấy onlineReady=true.
2. **Chi tiết thủ tục:** service Procedure trả thành phần giấy tờ có templateId; FE hiển thị nút “Điền đơn”.
3. **Mở đơn mới:** GET template, GET template/download-docx → đọc arrayBuffer/blob → editor import DOCX.
   Đây là tải dữ liệu vào ứng dụng web, không bắt người dân tự tải file rồi mở Word desktop.
4. **Lưu nháp:** editor export DOCX → POST draft multipart; giữ submissionId từ response.
5. **Sửa tiếp:** GET submission metadata + GET submission/download-docx → import editor; PUT draft multipart khi lưu.
6. **Hoàn thành:** chờ PUT/POST lưu nháp thành công → POST submit. FE hiển thị “Hoàn thành đơn”, editor read-only.
   submissionId gắn vào thành phần hồ sơ ở Workflow; giấy tờ khác vẫn thuộc luồng riêng.

Ví dụ adapter FE (editor.importDocx/exportDocx là hàm minh họa, thay bằng API của editor đã chọn):

```javascript
const base = "http://localhost:5000/api/document-form";
async function checked(response) {
  if (!response.ok) throw new Error(await response.text());
  return response;
}
async function openOriginal(templateId, editor) {
  const response = await checked(await fetch(`${base}/api/v1/form-templates/${templateId}/download-docx`));
  await editor.importDocx(await response.arrayBuffer());
}
async function saveDraft(editor, templateId, applicantId, submissionId) {
  const data = new FormData();
  data.append("applicantId", applicantId);
  if (!submissionId) data.append("templateId", templateId);
  data.append("file", await editor.exportDocx(), "don-da-dien.docx");
  const route = submissionId ? `${submissionId}/draft` : "draft";
  const response = await checked(await fetch(`${base}/api/v1/citizen/submissions/${route}`, {
    method: submissionId ? "PUT" : "POST", body: data
  })); // Không tự đặt Content-Type: trình duyệt thêm multipart boundary.
  return response.json();
}
Bộ kiểm thử tự động trong mục này đã được gỡ theo yêu cầu chủ dự án.json
{
  "title": "Dữ liệu không hợp lệ.",
  "status": 400,
  "instance": "/api/v1/procedure-manager/procedures",
  "code": "validation.failed",
  "traceId": "example-trace",
  "errors": { "Title": ["Tên thủ tục không hợp lệ."] }
}
```

Không dựa vào nội dung câu thông báo để điều khiển FE; ưu tiên HTTP status và code. IAM dùng
`validation_failed`, Procedure dùng `validation.failed` ở luồng validation nghiệp vụ. Các lỗi thường gặp:
`iam.csrf_rejected`, `iam.profile_not_found`, `iam.profile_exists`, `iam.self_disable`, `iam.last_admin`,
`procedure.not_found`, `procedure.category_not_found`, `procedure.code_exists`.

DocumentForm hiện có lỗi nghiệp vụ dạng `{code,message}`, lỗi model validation là ValidationProblemDetails;
không phải mọi lỗi ở mọi service đều cùng cấu trúc. FE nên hỗ trợ cả `title`, `message`, `errors`, và
response không có JSON nếu lỗi từ proxy.

- **HTTP:** 400
  - **Hành động phù hợp:** Hiển thị lỗi theo trường, sửa dữ liệu

- **HTTP:** 401
  - **Hành động phù hợp:** Thử refresh một lần theo luồng IAM; thất bại thì yêu cầu đăng nhập

- **HTTP:** 403
  - **Hành động phù hợp:** Kiểm tra quyền; riêng auth kiểm tra CSRF/Origin

- **HTTP:** 404
  - **Hành động phù hợp:** Đối tượng không tồn tại hoặc bị ẩn khỏi public

- **HTTP:** 409
  - **Hành động phù hợp:** Trùng mã, trạng thái không cho phép hoặc revision cũ; tải lại trước khi sửa

- **HTTP:** 413
  - **Hành động phù hợp:** Giảm kích thước upload/request

- **HTTP:** 502/503/504
  - **Hành động phù hợp:** Kiểm tra dịch vụ phụ thuộc/cấu hình/timeout; giữ dữ liệu người dùng đang chỉnh


### 9.2. Trình tự thử trên Swagger/Postman

1. Chạy service và dependency cần dùng; mở Swagger của đúng service. Cổng trong mục 1 là cấu hình, không khẳng
định tiến trình đang chạy.
2. IAM: register → login với X-CSRF-Protection → giữ cookie trong trình duyệt/cookie jar → Authorize access
token → GET me/profile. Khi gọi bằng Postman, bật lưu/gửi cookie đúng host/path.
3. IT_ADMIN: GET accounts/roles → gán PROCEDURE_MANAGER cho tài khoản kiểm thử → lấy token mới. Không có tài
khoản IT_ADMIN thì cần người vận hành cấp tài khoản ban đầu.
4. Procedure public: GET danh sách → GET chi tiết. Procedure manager: tạo/publish payload → kiểm tra versions
→ tắt status → xác nhận public không còn trả thủ tục đó nhưng manager vẫn thấy.
5. PDF: dùng extract-preview để kiểm tra đọc chữ; dùng drafts nếu cần lưu PDF, đối soát và xuất bản có nguồn
gốc. Chỉ nhấn publish khi dữ liệu được kiểm tra đầy đủ.
6. DocumentForm: tạo template → upload DOCX nguyên bản → FE import/export DOCX → lưu file nháp → chốt đơn. Xem mục 3 và phụ lục 6 cho hợp đồng online mới.

### 9.3. Đối chiếu mã nguồn khi API thay đổi

Nguồn chính là các thư mục `Controllers` và `Program.cs` của từng API, DTO/validator tầng Application, cấu
hình YARP và security IAM. Tài liệu này không thay đổi endpoint hoặc quyền. Khi thêm API, cần bổ sung
method/route, policy, DTO, status và luồng sử dụng tại đây để FE có một đầu mối tra cứu.


### Khắc phục lỗi DocumentForm local (07/10/2026)

Compose `docker/docker-compose.yml` dùng database riêng `wardmate_documentform_db`. Nếu log có
`created_at_utc does not exist` hoặc migration báo `application_forms already exists`, container đang
trỏ vào schema cũ trong `wardmate_db`; không xóa bảng hay ghi giả lịch sử migration để bỏ qua lỗi.
Khởi tạo database riêng, áp migration chuẩn và giữ database cũ để đối chiếu. Azurite chạy ngoài container
API nên không dùng loopback của API; mặc định Docker Desktop dùng DevelopmentStorageProxyUri
`http://host.docker.internal`. Có thể override bằng AZURE_BLOB_CONNECTION_STRING.

Luồng editor mới không dùng checksum/schema cũ. Không cần cấu hình online-config trước khi tạo draft.
Tên file có dấu/khoảng trắng được giải mã URL khi tải lại từ Blob. Backend lưu/tải nguyên bytes DOCX
đã nhận, không thêm trang formData và không ghi đè mẫu khi người dân lưu đơn.
## Bổ sung RBAC — Danh mục chức năng đã deploy (07/10/2026)

Database IAM deploy đã được bổ sung 27 permission bằng migration DeployedFeaturePermissionCatalog,
đưa tổng số permission lên 30. Không xóa/sửa ba permission cũ hoặc thu hồi các role-permission đã có.
Không tạo quyền cho các chức năng chưa xác nhận deploy như Analytics, SMS, RAG hoặc xác nhận sẵn sàng toàn hồ sơ.

Admin gọi GET /api/v1/rbac/permissions để lấy danh mục, GET /api/v1/rbac/roles/{roleId}/permissions
để xem quyền của role. Dùng các API gán/gỡ permission hiện có; không đoán permissionId, lấy ID từ response.
Tên quyền mới là tiếng Việt, module là IAM, ProcedureCatalog hoặc DocumentForm.

**Quan trọng về hiệu lực:** Migration này cập nhật danh mục quyền và phân quyền mặc định trong IAM,
không tự đổi authorization của các service. IAM vẫn dùng policy hiện có và phạm vi phường ở backend.
Procedure hiện dùng role PROCEDURE_MANAGER/IT_ADMIN; gỡ một permission procedure.* chưa chặn riêng endpoint.
DocumentForm đang nhận applicantId từ request và chưa tích hợp JWT theo code được kiểm tra; các permission
DocumentForm mới chưa khắc phục vấn đề đó. Không dùng việc ẩn menu ở FE thay cho bảo vệ API.

Access token đã phát hành không được sửa nội dung. Đăng nhập lại hoặc refresh qua IAM để nhận claim
permissions cập nhật; GET /api/v1/users/me dùng để tải lại thông tin quyền cho giao diện.
Dữ liệu public như danh sách thủ tục/danh mục vẫn là public, không yêu cầu thêm permission.
Quyền document.submissions.* mô tả thao tác trên đơn của chính mình, không cấp quyền xem đơn người khác.

Danh mục bổ sung và role được gán mặc định:
- `iam.accounts.read` — Xem tài khoản và hồ sơ trong phạm vi quản lý.
  Role: IT_ADMIN, MANAGER.

- `iam.accounts.manage` — Quản lý tài khoản và hồ sơ trong phạm vi được phép.
  Role: IT_ADMIN, MANAGER.

- `iam.wards.read` — Xem phường trong phạm vi quản lý.
  Role: IT_ADMIN, MANAGER.

- `iam.wards.manage` — Tạo phường và phân công phường công tác.
  Role: IT_ADMIN.

- `iam.rbac.manage` — Quản trị vai trò và quyền toàn hệ thống.
  Role: IT_ADMIN.

- `iam.audit.read` — Xem nhật ký phân quyền.
  Role: IT_ADMIN.

- `procedure.read` — Xem toàn bộ thủ tục, kể cả đã ngừng công khai.
  Role: IT_ADMIN, PROCEDURE_MANAGER.

- `procedure.create` — Tạo thủ tục.
  Role: IT_ADMIN, PROCEDURE_MANAGER.

- `procedure.update` — Cập nhật nội dung thủ tục.
  Role: IT_ADMIN, PROCEDURE_MANAGER.

- `procedure.publish` — Xuất bản dữ liệu thủ tục đã đối soát.
  Role: IT_ADMIN, PROCEDURE_MANAGER.

- `procedure.status` — Bật hoặc tắt thủ tục.
  Role: IT_ADMIN, PROCEDURE_MANAGER.

- `procedure.versions.read` — Xem lịch sử phiên bản thủ tục.
  Role: IT_ADMIN, PROCEDURE_MANAGER.

- `procedure.rollback` — Khôi phục phiên bản thủ tục.
  Role: IT_ADMIN, PROCEDURE_MANAGER.

- `procedure.source.read` — Đọc PDF gốc của phiên bản lịch sử.
  Role: IT_ADMIN, PROCEDURE_MANAGER.

- `procedure.categories.manage` — Thêm sửa xóa danh mục thủ tục.
  Role: IT_ADMIN, PROCEDURE_MANAGER.

- `procedure.drafts.read` — Xem bản nháp và PDF đối soát.
  Role: IT_ADMIN, PROCEDURE_MANAGER.

- `procedure.drafts.upload` — Tải PDF tạo bản nháp.
  Role: IT_ADMIN, PROCEDURE_MANAGER.

- `procedure.drafts.update` — Sửa dữ liệu bản nháp.
  Role: IT_ADMIN, PROCEDURE_MANAGER.

- `procedure.drafts.extract` — Đọc thử PDF và thử trích xuất lại.
  Role: IT_ADMIN, PROCEDURE_MANAGER.

- `procedure.drafts.publish` — Xác nhận và xuất bản bản nháp.
  Role: IT_ADMIN, PROCEDURE_MANAGER.

- `procedure.drafts.delete` — Xóa bản nháp chưa xuất bản.
  Role: IT_ADMIN, PROCEDURE_MANAGER.

- `document.templates.read` — Tra cứu và tải biểu mẫu gốc.
  Role: IT_ADMIN, PROCEDURE_MANAGER, MANAGER, FRONT_DESK_OFFICER, REGISTERED_CITIZEN.

- `document.templates.manage` — Tạo biểu mẫu và tải DOCX gốc.
  Role: IT_ADMIN, PROCEDURE_MANAGER.

- `document.submissions.read` — Xem đơn điện tử của chính mình.
  Role: IT_ADMIN, PROCEDURE_MANAGER, MANAGER, FRONT_DESK_OFFICER, REGISTERED_CITIZEN.

- `document.submissions.write` — Tạo và sửa nháp đơn điện tử của chính mình.
  Role: IT_ADMIN, PROCEDURE_MANAGER, MANAGER, FRONT_DESK_OFFICER, REGISTERED_CITIZEN.

- `document.submissions.submit` — Chốt đơn điện tử của chính mình.
  Role: IT_ADMIN, PROCEDURE_MANAGER, MANAGER, FRONT_DESK_OFFICER, REGISTERED_CITIZEN.

- `document.submissions.download` — Tải DOCX đã điền của chính mình.
  Role: IT_ADMIN, PROCEDURE_MANAGER, MANAGER, FRONT_DESK_OFFICER, REGISTERED_CITIZEN.


## Application Workflow — TASK-11: thẩm định, yêu cầu sửa và nộp lại

Swagger local: `http://localhost:5003/swagger` khi service chạy ở Development.
Gateway chuyển tiếp nguyên route `/api/v1/applications/...` và
`/api/v1/officer/applications/...` đến Workflow.
Tất cả API dưới đây dùng `Authorization: Bearer <accessToken>` của IAM.

### Luồng sử dụng

1. Công dân tạo hồ sơ, hoàn tất checklist rồi gọi API `submit` hiện có.
2. Lần nộp đầu tạo snapshot version 1 gồm form và toàn bộ checklist/file URL.
3. Cán bộ Một cửa mở danh sách chờ và tự tiếp nhận bằng `assign`.
4. Cán bộ xem version, tạo các nhận xét cụ thể, rồi gọi `request-revision`.
5. Công dân đọc nhận xét, chỉnh dữ liệu trên FE và gửi toàn bộ dữ liệu qua `resubmit`.
6. Backend tạo version kế tiếp, đóng nhận xét của phiên bản trước, chuyển về SUBMITTED.
   Cán bộ cũ tiếp nhận lại và dùng `diff` để đối chiếu.

Phạm vi quyền: các API `/officer/...` yêu cầu role `FRONT_DESK_OFFICER`.
Cán bộ không được tự thẩm định hồ sơ của chính mình, không nhận hồ sơ đang thuộc cán bộ khác.
API đọc comments/versions/diff chỉ cho chủ hồ sơ hoặc cán bộ đang thụ lý.
IT_ADMIN/MANAGER không tự động có quyền thẩm định trong task này.
JWT role được kiểm tra tại service; task này không thêm permission vào IAM deploy.

Hiện Application chưa có phường tiếp nhận và JWT chưa cấp phạm vi phường cho luồng này.
Danh sách chờ gồm hồ sơ chưa phân công và hồ sơ của chính cán bộ, chưa chia theo phường.
Không được hiểu đây là cơ chế cách ly hồ sơ giữa các phường đã hoàn chỉnh.

### Thay đổi tương thích của API hồ sơ hiện có

- `POST /api/v1/applications`: vẫn nhận `{procedureId, caseCode?, formData}` và trả 201.
  Theo yêu cầu ApplicationCode NOT NULL, mã HS nay được cấp ngay khi tạo DRAFT.
  Mã không đổi khi submit/nộp lại; có thể có khoảng trống trong dãy mã.
- `POST /api/v1/applications/{id}/submit`: vẫn trả 200, yêu cầu DRAFT và checklist
  bắt buộc COMPLETED; nay lưu snapshot version 1 cùng transaction với lịch sử.
- `GET /api/v1/applications/{id}`: chủ hồ sơ đọc được `assignedOfficerId`,
  `resubmitCount`, `currentVersionNumber`, `notes`, `documentsReadyAt` bổ sung.
  DRAFT có currentVersionNumber = 0. Không chuyển form/checklist thành dữ liệu dùng chung.
- API PATCH checklist cũ vẫn chỉ sửa DRAFT. Khi NEED_REVISION, FE gửi dữ liệu sửa
  bằng resubmit để form và checklist được kiểm tra/lưu cùng nhau.
- `userId` hiện có chính là CitizenId trong đặc tả; `history[].changedBy` là người
  chuyển trạng thái. Giữ tên cũ để không phá hợp đồng FE.

### GET /api/v1/officer/applications/pending

**Dùng để làm gì:** danh sách công việc chờ của cán bộ, hồ sơ nộp lâu nhất đứng trước.

**Cách gọi:** không có body. Query tùy chọn `status=SUBMITTED` hoặc `UNDER_REVIEW`,
`procedureId`, `submittedFrom`, `submittedTo` (ISO 8601 có múi giờ), `page=1`, `pageSize=20`.
Không truyền status lấy cả hai. Khoảng thời gian gồm hai đầu mút; nộp lại dùng thời điểm nộp mới.

**Kết quả:** 200 `{items, page, pageSize, total}`; items là thông tin gọn, không có form/file.
Trang rỗng vẫn 200. `pageSize` 1–100, page 1–1000000.

**Dùng sai:** 400 nếu status ngoài hai giá trị, phân trang sai hoặc ngày bắt đầu sau ngày kết thúc.
401 cần đăng nhập lại; 403 cần đúng role. Không dùng API này để lấy hồ sơ đã duyệt.

### POST /api/v1/officer/applications/{id}/assign

**Dùng để làm gì:** cán bộ tự nhận xử lý một hồ sơ SUBMITTED, chuyển sang UNDER_REVIEW.

**Cách gọi:** không body; cán bộ được lấy từ `sub` của JWT, không nhận officerId từ FE.

**Kết quả:** 200 `ReviewResultDto`, gồm `application`, `assignedOfficerId`,
`resubmitCount`, `currentVersionNumber`. Ghi lịch sử chuyển trạng thái cùng transaction.

**Dùng sai:** 404 không có hồ sơ; 403 tự nhận hồ sơ của mình/thiếu role;
409 hồ sơ đã được nhận, đang trạng thái khác hoặc không có snapshot hợp lệ;
409 `application.no_active_shift` (từ 16/12/2026) khi cán bộ không đang trong ca làm của phường hoặc đang nghỉ đã duyệt — FE hiện thông báo "Chỉ nhận hồ sơ mới trong ca làm việc", không thử lại tự động. Hồ sơ đã nhận trước đó vẫn xử lý được ngoài ca, ngày nghỉ, ngày lễ.
Tải lại danh sách khi 409. Hai cán bộ nhận đồng thời chỉ một người thành công.

### POST /api/v1/officer/applications/{id}/comments

**Dùng để làm gì:** đánh dấu chính xác ô nhập hoặc giấy tờ cần sửa trên version hiện tại.

**Cách gọi:** cán bộ đang thụ lý hồ sơ UNDER_REVIEW gửi:

```json
{
  "versionNumber": 1,
  "targetType": "FORM_FIELD",
  "targetId": "/formData/fullName",
  "fieldLabel": "Họ và tên",
  "commentText": "Vui lòng nhập họ tên đúng theo giấy tờ."
}
```

FORM_FIELD dùng đường dẫn JSON Pointer: `/formData/address/city`,
`/formData/children/0/name`. Ký tự `/` trong tên key viết `~1`, `~` viết `~0`.
Đích phải tồn tại trong snapshot và là giá trị lá (hoặc object/array rỗng).
CHECKLIST_ITEM dùng UUID dòng checklist từ `application.checklists[].id`, không dùng code giấy tờ.
TargetId tối đa 100 ký tự; label 255; commentText 4000, đều không rỗng.

**Kết quả:** 200 ReviewResultDto; nhận xét OPEN gắn với phiên bản hiện tại.
Gọi GET comments để lấy id/nội dung nhận xét vừa tạo.

**Dùng sai:** 400 ô/giấy tờ không tồn tại hoặc nội dung sai;
403 không phải cán bộ thụ lý; 409 trạng thái/version đã thay đổi. Tải lại versions trước khi bắt lỗi.
Không dùng version cũ để đánh dấu dữ liệu mới.

### POST /api/v1/officer/applications/{id}/request-revision

**Dùng để làm gì:** gửi yêu cầu chỉnh sửa sau khi đã tạo nhận xét chi tiết.

**Cách gọi:** cán bộ thụ lý gửi `{"reason":"Vui lòng bổ sung giấy tờ và sửa các ô đã đánh dấu."}`.
Reason bắt buộc, tối đa 4000 ký tự.

**Kết quả:** 200 ReviewResultDto, NEED_REVISION; reason lưu vào notes và lịch sử.

**Dùng sai:** 409 nếu chưa có nhận xét OPEN của version hiện tại hoặc không còn UNDER_REVIEW.
Tạo nhận xét trước. 403 nếu người gọi không thụ lý hồ sơ; 400 nếu lý do rỗng.

### POST /api/v1/applications/{id}/resubmit

**Dùng để làm gì:** chủ hồ sơ gửi dữ liệu đã sửa trong một lần nộp lại.

**Cách gọi:** chỉ ở NEED_REVISION. Gửi toàn bộ formData mới và mọi dòng checklist,
bao gồm cả dòng tùy chọn và dòng không đổi:

```json
{
  "expectedVersionNumber": 1,
  "formData": { "fullName": "Nguyễn Văn A" },
  "checklists": [
    {
      "id": "11111111-1111-1111-1111-111111111111",
      "status": "COMPLETED",
      "fileUrl": "https://example.invalid/giay-to-da-sua.pdf",
      "note": "Đã thay giấy tờ"
    }
  ]
}
```

Dùng id thật của hồ sơ; ví dụ trên chỉ minh họa. Status PENDING hoặc COMPLETED.
FileUrl HTTPS tối đa 500 ký tự, hoặc null để bỏ liên kết; note tối đa 4000 ký tự.
FormData là object tối đa 64 KiB. Checklist rỗng `[]` chỉ khi hồ sơ không có checklist.
Không thể thay đổi tiêu đề, tính bắt buộc hay thêm/bỏ checklist trong API này.

**Kết quả:** 200 ReviewResultDto. ResubmitCount tăng một; snapshot version kế tiếp
được tạo; nhận xét OPEN của version trước thành RESOLVED; hồ sơ về SUBMITTED,
giữ cán bộ cũ và mã HS. RESOLVED có nghĩa đã nộp lại, chưa phải cán bộ duyệt nội dung sửa.
Toàn bộ thao tác cùng transaction, không có trường hợp lưu nửa chừng.

**Dùng sai:** 404 hồ sơ không thuộc bạn; 409 sai trạng thái hoặc expectedVersionNumber cũ;
400 thiếu/trùng checklist, form không đúng hoặc URL sai; 422 checklist bắt buộc chưa COMPLETED,
response `missingItems` chỉ ra giấy tờ cần hoàn tất. Không được chỉ gửi các ô đã sửa:
các ô bị bỏ khỏi formData sẽ được xem là bị xóa và hiển thị trong diff.

API chưa kiểm chứng nội dung file hay liên kết DocumentForm submission; COMPLETED là trạng thái
đã khai báo. Không xem đây là bằng chứng giấy tờ đã được xác thực.

### GET /api/v1/applications/{id}/comments

**Dùng để làm gì:** công dân biết cần sửa gì; cán bộ xem các nhận xét của mình trên hồ sơ.

**Cách gọi:** không body. Query `versionNumber=1`, `status=OPEN` hoặc `RESOLVED` tùy chọn.
Không truyền bộ lọc sẽ nhận toàn bộ nhận xét của hồ sơ.

**Kết quả:** 200 mảng CommentDto: id, applicationVersionId, versionNumber, officerId,
targetType, targetId, fieldLabel, commentText, status, createdAt, updatedAt.
Không có nhận xét phù hợp trả `[]`.

**Dùng sai:** 404 ngoài phạm vi truy cập hoặc version không thuộc hồ sơ;
400 số phiên bản/status sai. Nhận xét cũ vẫn còn để đối chiếu, không bị xóa khi nộp lại.

### GET /api/v1/applications/{id}/versions

**Dùng để làm gì:** lấy dữ liệu đóng băng cho màn hình xem hồ sơ và so sánh các lần nộp.

**Cách gọi:** không body; chủ hồ sơ hoặc cán bộ thụ lý. Cán bộ cần assign trước khi đọc.

**Kết quả:** 200 mảng VersionDto tăng dần theo versionNumber, gồm id, versionNumber,
submittedBy, submittedAt và snapshotData (thông tin hồ sơ, formData, checklists/file URL).
DRAFT chưa nộp trả `[]`. Snapshot không đổi khi các lần nộp sau sửa dữ liệu.

**Dùng sai:** 404 hồ sơ không tồn tại hoặc không thuộc phạm vi. Không dùng thời điểm updatedAt
của hồ sơ thay cho submittedAt của phiên bản; không gửi snapshotData vào API sửa trực tiếp.

### GET /api/v1/applications/{id}/diff?fromVersion=1&toVersion=2

**Dùng để làm gì:** xem những ô/giấy tờ đã đổi giữa hai lần nộp.

**Cách gọi:** chọn hai số phiên bản của cùng hồ sơ; toVersion lớn hơn fromVersion.
Chủ hồ sơ và cán bộ thụ lý được đọc.

**Kết quả:** 200 mảng các thay đổi: fieldKey, fieldLabel, oldValue, newValue,
hasChanged=true, associatedComments, oldExists, newExists.
Không có thay đổi trả `[]`. Diff đi sâu vào object/array của form;
checklist so theo UUID, không theo vị trí trong mảng. File URL đổi có fieldKey
`/checklists/{uuid}/fileUrl`. Giá trị bị xóa được phân biệt với giá trị null qua cờ Exists.
FieldLabel dùng nhãn nhận xét khi có, nếu không dùng đường dẫn fieldKey.
AssociatedComments chỉ gồm nhận xét thuộc hai phiên bản đang đối chiếu.

**Dùng sai:** 400 số phiên bản sai/thứ tự sai; 404 thiếu một phiên bản hoặc không có quyền đọc hồ sơ.
So sánh chuỗi JSON nguyên văn trên FE có thể tạo khác biệt giả do thứ tự key; dùng kết quả API.

### Migration và môi trường

Migration `20261008004706_ApplicationReviewVersions` tạo application_versions/application_comments,
FK ràng buộc comment thuộc đúng hồ sơ/version, unique `(application_id, version_number)` và index hàng chờ.
Hồ sơ SUBMITTED cũ (API cũ đã khóa sửa) được backfill version 1 từ dữ liệu hiện có;
DRAFT cũ được cấp mã, chưa tạo snapshot. Không tái dựng lịch sử không tồn tại.
APPROVED/CANCELLED đã là trạng thái hợp lệ trong schema, chưa có API duyệt/hủy trong TASK-11.

Connection key vẫn là `ConnectionStrings__WorkflowDatabase`. Cấu hình local hiện dùng database độc lập
`wardmate_workflow_db`; giữ tên đang dùng để không làm mất kết nối dữ liệu cũ.
Nếu môi trường mới dùng tên `wardmate_application_db` trong đặc tả, trỏ connection string đến database đó
và chạy migration của Workflow. Không trỏ vào database IAM/Procedure.
Chưa áp dụng migration trên Azure trong task này.


## FE Vercel — cấu hình truy cập API (09/10/2026)

Origin được cho phép: `https://wardmate-frontend.vercel.app` (không dấu `/` cuối).
Policy dùng chung ở Gateway, IAM, Workflow, Procedure và DocumentForm; cho phép credentials,
GET/POST/PUT/PATCH/DELETE/OPTIONS và Content-Type/Authorization/X-CSRF-Protection.
Development vẫn mặc định hỗ trợ localhost:5173 và localhost:3000.
Nếu có Cors__AllowedOrigins__* trên Azure, danh sách đó thay thế mặc định: phải thêm domain Vercel vào đó.

IAM mặc định SameSite=None, HttpOnly và Secure. FE gọi login/refresh/logout với `credentials: 'include'`
(axios: `withCredentials: true`) và `X-CSRF-Protection: 1` cho các POST auth.
API cần quyền vẫn phải có Bearer token; CORS không cấp role hoặc bỏ authorization.
Dùng một API origin nhất quán cho toàn bộ auth, ưu tiên Gateway và route `/api/v1/auth/...`.
Cookie host-only không chuyển từ IAM trực tiếp sang Gateway. Trình duyệt chặn cookie bên thứ ba
vẫn có thể chặn refresh; khi đó cần kiến trúc proxy/domain cùng site.

Azure: cập nhật/deploy lại image chứa SharedKernel cho Gateway/IAM/Workflow/Procedure/DocumentForm.
Nếu môi trường đã override cấu hình, đặt:

```text
Cors__AllowedOrigins__0=https://wardmate-frontend.vercel.app
AuthCookie__SameSite=None
AuthCookie__AllowInsecureLocalhost=false
```

Hai biến AuthCookie chỉ đặt tại IAM. Không cần thêm domain Azure API vào allowlist chỉ để Swagger cùng origin.
Local HTTP nếu chủ động bật AllowInsecureLocalhost=true phải override SameSite=Strict hoặc Lax;
không dùng cấu hình đó cho FE Vercel gọi Azure. Không có endpoint/DTO mới trong lần cập nhật này.

## Hoàn thiện Tuần 1–4 — IAM directory, permission và hồ sơ theo phường (09/10/2026)

Mục này cập nhật các giới hạn của TASK-11 phía trên: hàng đợi nay đã phân theo phường,
đã có DOCUMENTS_READY (thay luồng cũ) và kiểm permission theo từng chức năng.
Không thay đổi API DocumentForm của BE khác trong đợt này.

### GET /api/v1/manager/officers

**Mục đích:** Manager tìm cán bộ Một cửa do phường mình quản lý.

**Quyền:** tài khoản MANAGER đang hoạt động, đã gán phường, có `iam.accounts.read`.
Phạm vi được lấy từ database IAM; không tin WardCode do FE gửi để mở rộng quyền.

**Cách gọi:** không body. Ví dụ:
`/api/v1/manager/officers?wardCode=WARD_A&assignedCategory=1&page=1&pageSize=20`.
Query tùy chọn: wardCode, assignedCategory (ID số nguyên của danh mục Procedure), search, role;
page mặc định 1, pageSize mặc định 20 (tối đa 100).
AssignedCategory lọc metadata lĩnh vực, không giới hạn cán bộ chỉ được thụ lý lĩnh vực đó.

**Kết quả:** 200 `{items,page,pageSize,total}`. Mỗi item: id, username, email, fullName,
identityNumber, isActive, wardCode, roles[], assignedCategories[], permissions[] (từ 09/11/2026, BE-G: mã quyền của **chính người được liệt kê**, bỏ trùng, không có quyền thì `[]`, không bao giờ `null`; dùng chung cho `GET /api/v1/admin/users`). Không trả passwordHash/token.
Chỉ cán bộ thuộc phường Manager và không kiêm vai trò đặc quyền ngoài FD/Citizen được hiển thị.
Lọc sang phường khác trả danh sách rỗng; phạm vi áp dụng trước total/phân trang.

**Dùng sai:** 400 khi page/pageSize/category sai; 401 chưa đăng nhập/tài khoản bị khóa;
403 thiếu permission, không phải Manager hoặc chưa có phường. Kiểm tra tài khoản/phường với Admin.

### GET /api/v1/admin/users

**Mục đích:** IT_ADMIN tra cứu toàn bộ người dùng kể cả tài khoản bị khóa.

**Quyền:** IT_ADMIN có `iam.accounts.read`. Manager không dùng API này.

**Cách gọi:** không body; query `search` tìm chuỗi trong username, họ tên, email hoặc CCCD (từ 08/11; bỏ ký tự `@` ở đầu, `@frontdesk` = `frontdesk`),
`role=FRONT_DESK_OFFICER`, `page`, `pageSize`; có thể thêm wardCode/assignedCategory.
Search không phân biệt hoa thường; `%` và `_` được hiểu là ký tự tìm kiếm, không là wildcard.

**Kết quả:** 200 DirectoryPage giống API cán bộ; tìm không có kết quả trả items rỗng, total=0.

**Dùng sai:** 403 thiếu quyền/không phải IT_ADMIN; 400 từ khóa quá 255 ký tự hoặc phân trang sai.
Không sử dụng API này để lấy mật khẩu hay dữ liệu token.

### PUT /api/v1/manager/officers/{userId}/categories

**Mục đích:** Manager/Admin cập nhật metadata lĩnh vực phụ trách phục vụ bộ lọc cán bộ.

**Quyền:** `iam.accounts.manage` và phạm vi quản lý hiện có; Manager chỉ sửa FD của phường mình.

**Cách gọi:** body `{"categories":[1,2]}`. Mã là ID danh mục từ Procedure Catalog.
Mảng thay thế toàn bộ metadata hiện tại; `[]` xóa danh sách lĩnh vực.
Đây là logical reference, không tạo khóa ngoại sang database Procedure và không giới hạn queue theo lĩnh vực.
Backend kiểm mã nguyên dương, không trùng, tối đa 100; chưa xác minh sự tồn tại qua service Procedure.
FE nên chọn từ API danh mục thay vì nhập ID tự do.

**Kết quả:** 204 không body; gọi lại danh sách cán bộ để thấy thay đổi.

**Dùng sai:** 400 mảng null/mã âm/trùng/quá giới hạn; 404 không có FD trong phạm vi được phép;
403 thiếu permission. Không dùng API này để chuyển phường hoặc cấp role.

### GET /api/v1/wards

**Mục đích:** cung cấp danh sách phường/xã tiếp nhận để công dân chọn khi tạo hồ sơ.

**Cách gọi:** công khai, không body. Trả 200 `[{id,code,name,status,statusChangedAtUtc}]` sắp xếp theo code.
Từ 23/12/2026 mặc định **chỉ trả phường ACTIVE** (đang nhận hồ sơ mới). Thêm `?includeInactive=true` để lấy mọi phường, dùng khi hiện tên phường của hồ sơ cũ.
Đây là các phường đã tạo trong IAM, không tự đồng bộ danh mục hành chính quốc gia.
Danh sách rỗng cần Admin tạo phường qua API quản trị hiện có.

### GET /api/v1/users/access-context

**Mục đích:** Workflow xác minh quyền và phường hiện hành của người đang gửi request.

**Cách gọi:** Bearer token IAM; không nhận userId/ward từ query hoặc body.

**Kết quả:** 200 `{userId,wardCode,roles,permissions}`, Cache-Control no-store.
401 nếu token không hợp lệ hoặc tài khoản bị khóa/không tồn tại.
Đây là ngữ cảnh của chính người đăng nhập, không phải API tra quyền tùy ý của người khác.

### Tạo hồ sơ và hàng đợi theo phường

`POST /api/v1/applications` vẫn dùng workflow.create, nay **bắt buộc wardCode**:

```json
{
  "procedureId": "11111111-1111-1111-1111-111111111111",
  "wardCode": "WARD_A",
  "caseCode": null,
  "formData": { "fullName": "Nguyễn Văn A" }
}
```

Chọn mã thật từ GET /api/v1/wards; thay procedureId bằng ID thủ tục đang hoạt động.
Mã được trim/viết hoa. 400 application.invalid_ward nếu không tồn tại;
503 application.iam_unavailable nếu không xác minh được IAM, không bỏ qua kiểm tra.
WardCode lưu vào hồ sơ, snapshot mới, detail và summary. Không lấy phường cư trú của công dân
làm phường tiếp nhận tự động và không cho FE thay phường khi resubmit.

GET /api/v1/officer/applications/pending chỉ thấy SUBMITTED/UNDER_REVIEW đúng WardCode hiện hành,
chưa có cán bộ hoặc đã thuộc chính cán bộ đó. Bộ lọc status/procedure/date/paging/FIFO giữ nguyên.
Thiếu phường trả danh sách rỗng; cán bộ khác phường không được assign, comment, request-revision,
confirm-readiness hoặc đọc phiên bản/diff của hồ sơ không thuộc mình.

Workflow gọi IAM bằng token của request để cập nhật permissions/ward/roles trước authorization.
Chuyển phường/thu hồi quyền/khóa tài khoản có hiệu lực ở request tiếp theo, không chờ token hết hạn.
IAM không truy cập được trả 503; không quay về dùng quyền/phường cũ trong JWT.
Cấu hình Workflow `Iam__BaseUrl` (Compose: http://iam-api:8080/; chạy trực tiếp mặc định localhost:5001).

Hồ sơ cũ được giữ WardCode=null vì không đủ dữ liệu xác định phường. Các hồ sơ này bị loại khỏi queue,
DRAFT thiếu phường không được submit (409 application.ward_required). Cần kế hoạch bổ sung địa bàn
có kiểm chứng trước khi đưa hồ sơ cũ vào vận hành; migration không tự gán toàn bộ vào một phường.

### POST /api/v1/officer/applications/{id}/confirm-readiness

**Mục đích:** cán bộ xác nhận bộ giấy tờ đã được kiểm tra, sẵn sàng tải/in mang đến phường. Không xác nhận sẵn sàng hoặc từ chối giải quyết thủ tục hành chính trên WardMate.

**Ai dùng:** FRONT_DESK_OFFICER có permission `workflow.readiness.confirm`, cùng phường, đã được phân công hồ sơ; không phải chủ hồ sơ. Gửi Bearer token, không cần body.

**Khi gọi:** hồ sơ UNDER_REVIEW, có snapshot đã nộp, không còn comment OPEN trên phiên bản hiện tại, checklist bắt buộc COMPLETED. Server xác minh tài liệu bắt buộc/các mục COMPLETED qua DocumentForm (file tồn tại, đúng checklist/template, loại bản và số lượng).

**Thành công:** 200 ReviewResultDto, `application.status=DOCUMENTS_READY`, `application.documentsReadyAt` UTC; ghi history và Outbox cùng transaction. Không tạo thêm version nộp: giữ snapshot hiện tại. Không cho sửa checklist, upload/xóa/annotate hay thêm comment sau xác nhận. Người dân gọi generate-pdf với submissionId đã lưu để tải giấy tờ rồi đến phường.

**Gọi sai và cách xử lý:** 401 đăng nhập lại; 403 `application.forbidden` (ProblemDetails JSON) khi sai quyền/không phải cán bộ đang thụ lý/khác phường hoặc tự xác nhận; 404 không có hồ sơ trong phạm vi; 409 sai trạng thái, thiếu snapshot, `application.open_comments` hoặc `application.checklist_incomplete`. Có comment OPEN thì dùng request-revision, công dân sửa và resubmit, cán bộ nhận lại để kiểm tra. 422 `application.documents_incomplete` có missingChecklistIds: bổ sung tài liệu tương ứng; 503 `application.documents_unavailable`: kiểm tra DocumentForm/Blob rồi thử lại. Không tự đổi trạng thái trên FE. Gọi xác nhận trực tiếp lần hai trả 409; GET trạng thái trước khi thử lại sau timeout.

### Endpoint cũ đã bỏ và tương thích DocumentForm

- POST /api/v1/officer/applications/{id}/approve và /reject đã bỏ (không còn trong Swagger; không còn chuyển trạng thái mới sang APPROVED/REJECTED).
- POST /api/v1/officer/submissions/{submissionId}/confirm-readiness thay /approve. Đây là API chuyển tiếp xác nhận **toàn Application** qua Workflow, không duyệt riêng một form. Body tùy chọn `{ "officerId": "GUID người gọi" }`; không được giả danh cán bộ khác. Yêu cầu vai trò `FRONT_DESK_OFFICER` không kiêm `MANAGER`. 200 có submissionId/message; nếu cán bộ đã mất quyền thụ lý (hoặc Workflow trả 403 khi đồng thời chuyển hồ sơ), DocumentForm trả 403 `document.application_forbidden`; các lỗi nghiệp vụ khác từ Workflow (ví dụ 409) trả bằng ProblemDetails `document.workflow_review_failed`. Hồ sơ đã DOCUMENTS_READY thì đồng bộ và trả 200, không ghi history mới.
- Generate/list/download PDF yêu cầu Workflow DOCUMENTS_READY. DocumentForm đồng bộ Submitted → ReadyForDownload khi kiểm tra truy cập. 409 `document.application_not_ready` thì hoàn tất kiểm tra hồ sơ trước; 400 `document.submission_not_ready` thì kiểm tra trạng thái form đã nộp. Không cho cán bộ bỏ qua điều kiện sẵn sàng.
- GET /api/v1/applications/{id}/confirm-readinessd-qr và /approved-qr/image giữ tên route để tương thích, nhưng QR chỉ tham chiếu bộ giấy tờ chuẩn bị; không phải quyết định, chữ ký hay con dấu hành chính. Từ 09/11/2026 QR tự tạo khi gọi API này lúc hồ sơ đã DOCUMENTS_READY/OFFICIALLY_RECEIVED, không cần xuất PDF trước; `submissionId` có thể `null` nếu hồ sơ không có đơn DOCX. Bảng document.approved_qrs giữ tên cũ, không cần đổi dữ liệu.
- Dữ liệu APPROVED/REJECTED, approved_at và lịch sử cũ được giữ nguyên; không tự gán DOCUMENTS_READY. Hồ sơ cũ chỉ đọc, không dùng làm điều kiện xuất PDF mới. Cần kế hoạch đối soát riêng nếu muốn chuyển dữ liệu cũ.
- DTO Application thay approvedAt bằng documentsReadyAt. FE đổi nút thành “Xác nhận giấy tờ sẵn sàng”, bỏ nút từ chối; thiếu giấy tờ dùng “Yêu cầu bổ sung”.
- Migration IAM chuyển các grant workflow.approve sang workflow.readiness.confirm, gỡ workflow.approve/reject. Workflow đọc quyền hiện tại từ IAM ở mỗi request; FE nên đăng nhập/refresh sau migrate IAM để cập nhật menu và claims. Role chỉ có quyền reject cũ không tự được quyền xác nhận.

### Permission đang được thực thi

IAM kiểm quyền từ DB tại request; giữ các ràng buộc phạm vi/anti-escalation có sẵn.
- Xem tài khoản/người dùng/hồ sơ quản trị: iam.accounts.read.
- Tạo FD, sửa trạng thái/hồ sơ, cấp/gỡ role FD, gán lĩnh vực: iam.accounts.manage.
- Xem phường quản trị: iam.wards.read; tạo/gán phường: iam.wards.manage.
- Quản trị role/permission: iam.rbac.manage; audit: iam.audit.read.
- Hồ sơ cá nhân vẫn iam.profile.read/iam.profile.write.

Procedure không còn cho phép role IT_ADMIN/PROCEDURE_MANAGER tự vượt kiểm tra permission.
Dùng 15 mã đã seed: procedure.read/create/update/publish/status, procedure.versions.read,
procedure.rollback, procedure.source.read, procedure.categories.manage,
procedure.drafts.read/upload/update/extract/publish/delete.
API biểu mẫu chọn cho Procedure dùng procedure.read; API public vẫn công khai.
Procedure đọc permissions từ JWT: đăng nhập/refresh sau khi thay grant; token cũ có quyền cũ đến hết hạn.

Workflow dùng 13 mã: workflow.create/read/checklist.write/submit/resubmit,
workflow.comments.read/versions.read/diff.read, workflow.queue.read/assign/comments.write,
workflow.revision.request/readiness.confirm. Mỗi endpoint cần mã tương ứng cùng phạm vi chủ hồ sơ/cán bộ.
Migration IAM cấp 8 quyền cá nhân/đọc trong phạm vi cho 5 role chuẩn; 6 quyền thẩm định chỉ cho FD.
IT_ADMIN/MANAGER không tự có quyền thẩm định toàn hệ thống.

### Triển khai thay đổi

1. Áp dụng migration IAM OfficerDirectoryCategories: assigned_categories và 14 permission Workflow.
2. Deploy IAM có access-context/wards trước khi deploy Workflow phụ thuộc hai API này.
3. Áp dụng migration Workflow WardScopedFinalDecisions (WardCode, index, trạng thái REJECTED).
4. Cấu hình Iam__BaseUrl đúng origin IAM trên môi trường đích; deploy Workflow/Procedure/Gateway mới.
5. FE bổ sung chọn phường khi tạo hồ sơ, bộ lọc cán bộ và xử lý hai trạng thái cuối.

Các bước trên là hướng dẫn bàn giao; chưa được chạy trên Azure trong phiên này.

## TASK-25 — Thông báo trong ứng dụng (AnalyticsSystem / SignalR)

### Kết nối thông báo realtime

Địa chỉ local trực tiếp: `http://localhost:5006/hubs/notifications`.
Qua YARP hiện có: `http://localhost:5000/api/analytics-system/hubs/notifications`.
Đây là SignalR Hub, không phải REST controller; Swagger không liệt kê các hub methods.

Dành cho người dùng đã đăng nhập. FE dùng **access token** IAM, không dùng refresh cookie làm token kết nối. JWT key/issuer/audience của AnalyticsSystem phải khớp IAM. Khi kết nối, backend kiểm tra tài khoản qua IAM `/api/v1/users/access-context`; IAM không truy cập được hoặc tài khoản bị khóa thì kết nối bị đóng.

- `POST /hubs/notifications/negotiate?negotiateVersion=1`: SignalR SDK tự gọi, không có body nghiệp vụ; thành công 200 với thông tin transport, thiếu/sai/hết hạn JWT trả 401.
- `GET /hubs/notifications`: SDK thiết lập WebSocket (101 khi nâng cấp thành công); SSE/Long Polling do SDK quản lý nếu cần.
- Browser WebSocket/SSE gửi JWT qua query `access_token`; backend chỉ chấp nhận cách này ở đường dẫn hub. Không ghi URL có token vào log/telemetry. Dùng HTTPS trên Azure.
- Mỗi connection được vào `user_{userId}` từ JWT. Nhiều tab/thiết bị của cùng người dùng đều nhận thông báo.
- Chỉ `FRONT_DESK_OFFICER` hoặc `MANAGER` có phường trong ngữ cảnh IAM được thêm vào `ward_{wardCode}`. Không có phương thức để client tự tham gia nhóm.
- Nhóm phường được xác định tại thời điểm kết nối; khi đổi phường/role cần ngắt và kết nối lại. Token hết hạn thì backend đóng kết nối. Task này chưa cung cấp cơ chế thu hồi ngay mọi connection đang mở khi IAM thay đổi quyền.

### Các thao tác FE gọi trên Hub

**`GetNotifications(page, pageSize)` — Lấy thông báo của chính mình**

Dùng khi mở danh sách thông báo hoặc kết nối lại sau mất mạng. Gọi `connection.invoke("GetNotifications", 1, 20)`. Trả mảng `NotificationDto`, mới nhất trước, chỉ kênh IN_APP. Không có tham số userId; không thể đọc thông báo của người khác. Trang từ 1 đến 1000000, pageSize từ 1 đến 100; sai giới hạn thì promise bị reject với thông báo tiếng Việt. Trang không có dữ liệu trả mảng rỗng.

**`GetUnreadCount()` — Lấy số thông báo chưa đọc**

Gọi khi cần đồng bộ lại huy hiệu chuông. Trả số nguyên của chính người đang kết nối. Khi connect và sau thay đổi, server còn tự gửi event `UpdateUnreadCount`. Realtime có thể ngắt hoặc các sự kiện đồng thời đến khác thứ tự; khi mở chuông/reconnect nên đọc lại số từ DB bằng phương thức này.

**`MarkRead(notificationId)` — Đánh dấu một thông báo đã đọc**

Gọi khi người dùng mở thông báo. Thành công promise hoàn tất, server cập nhật `is_read`, `read_at` UTC và phát `UpdateUnreadCount` tới các connection cùng người dùng. Gọi lại cùng id không đổi thời điểm đọc lần đầu. Id không tồn tại hoặc thuộc người khác đều trả lỗi “Không tìm thấy thông báo của bạn”; FE tải lại danh sách thay vì thử id của người khác. Hub invocation errors dùng cơ chế lỗi SignalR, không phải HTTP ProblemDetails cho từng phương thức.

**`MarkAllRead(before?)` — Đánh dấu tất cả đã đọc (từ 12/11/2026, NOTIFY-READALL-01)**

Dùng cho nút "Đánh dấu tất cả là đã đọc" ở chuông và trang thông báo; thay cho vòng lặp `MarkRead` từng thông báo (vòng lặp chỉ đánh dấu được trang đã tải và làm chuông đếm lùi từng số). Gọi `await connection.invoke("MarkAllRead", new Date().toISOString())` — truyền thời điểm người dùng bấm để thông báo vừa đến trong lúc xử lý vẫn chưa đọc; truyền `null` (hoặc không truyền) để đánh dấu tất cả. Phạm vi đúng như `GetUnreadCount`: chỉ thông báo IN_APP của chính người đang kết nối, không gắn phường hoặc gắn phường hiện tại (Manager/cán bộ đã chuyển phường không đánh dấu thông báo của phường cũ). Kết quả: số thông báo vừa đánh dấu (0 nếu không có gì — không phải lỗi). Server phát `UpdateUnreadCount` tới các tab cùng tài khoản; một tab có thể nhận cùng số hai lần, FE chỉ gán số. Sau khi gọi, FE đặt `isRead = true` cho các mục đang hiển thị có `createdAt <= before`, hoặc tải lại trang bằng `GetNotifications`. Thời gian gửi lên phải có múi giờ (`toISOString()` có `Z`); thiếu múi giờ server coi là UTC. Đồng hồ máy người dùng có thể lệch giờ máy chủ; nếu lệch chậm, thông báo vừa tạo trước lúc bấm có thể còn chưa đọc. Cách chắc hơn là truyền `createdAt` của thông báo mới nhất đang hiển thị.

### Event backend gửi tới FE

- `ReceiveNotification(notification)`: có thông báo mới đã lưu thành công vào DB. Thêm vào danh sách theo `id` (khử trùng nếu đã có).
- `UpdateUnreadCount(unreadCount)`: cập nhật số ở chuông thông báo.

`NotificationDto` gồm `id`, `recipientUserId`, `applicationId` (nullable), `title`, `content`, `type`, `channel`, `isRead`, `readAt` (nullable), `actionUrl` (nullable), `createdAt`. Thời gian là UTC. Render title/content như text, không render HTML trực tiếp. `actionUrl` là đường dẫn tương đối nội bộ FE; nó không thay thế kiểm tra quyền ở API hồ sơ.

Ví dụ với package FE `@microsoft/signalr`:

```javascript
import * as signalR from "@microsoft/signalr";

const connection = new signalR.HubConnectionBuilder()
  .withUrl("http://localhost:5006/hubs/notifications", {
    accessTokenFactory: () => getCurrentAccessToken(),
  })
  .withAutomaticReconnect()
  .build();

connection.on("ReceiveNotification", item => showNotification(item));
connection.on("UpdateUnreadCount", count => updateBellCount(count));
connection.onreconnected(async () => {
  renderNotifications(await connection.invoke("GetNotifications", 1, 20));
  updateBellCount(await connection.invoke("GetUnreadCount"));
});
await connection.start();
renderNotifications(await connection.invoke("GetNotifications", 1, 20));
// Khi người dùng mở một thông báo:
// await connection.invoke("MarkRead", notificationId);
// Nút "Đánh dấu tất cả là đã đọc":
// const marked = await connection.invoke("MarkAllRead", new Date().toISOString());
Bộ kiểm thử tự động trong mục này đã được gỡ theo yêu cầu chủ dự án.json
{
  "expectedUpdatedAt": "2026-10-14T00:00:00Z",
  "decisionNumber": "QD-123",
  "effectiveDate": "2026-10-14",
  "items": [
    { "checklistId": "DOC-1", "caseCode": null, "submissionType": "NOP",
      "itemName": "Tờ khai", "documentCopyType": "ORIGINAL", "quantity": 1,
      "conditionNote": null, "isMandatory": true }
  ]
}
```
Thay expectedUpdatedAt bằng giá trị thật từ response mới nhất. items=[] xóa toàn bộ checklist;
không dùng khi chỉ định xóa một dòng. caseCode null/rỗng là giấy tờ chung; nếu có mã phải thuộc cases.
200 trả ProcedureDetailDto, giữ lại updatedAt mới cho lần lưu tiếp. 400: dữ liệu sai, trùng mã,
mã trường hợp không tồn tại, thiếu ngày/quyết định hoặc quá 500 mục. 401/403: kiểm tra token/quyền.
404: thủ tục không tồn tại. 409 procedure.concurrent_update: người khác đã sửa, GET lại và đối chiếu,
không tự gửi đè. Mỗi lần lưu thành công chụp trạng thái cũ vào versions trong cùng transaction.
Không cập nhật bảng Application; các hồ sơ đã tạo giữ checklist riêng. Chỉ hỗ trợ quản lý
checklist của Procedure chính thức; bản nháp vẫn dùng PUT drafts/{id} và revision hiện có.

## Khai báo giấy tờ minh chứng và kiểm tra điều kiện nộp hồ sơ (Application Checklist)

Khi tạo hồ sơ (`POST /api/v1/applications`), toàn bộ yêu cầu checklist đã duyệt từ thủ tục sẽ được sao chép nguyên vẹn (snapshot) vào hồ sơ, bao gồm: thứ tự sắp xếp (`sortOrder`), trường hợp áp dụng (`caseCode`), hình thức nộp (`submissionType`: `NOP` hoặc `XUAT_TRINH`), loại bản sao (`documentCopyType`: `ORIGINAL`, `CERTIFIED_COPY`, `REGULAR_COPY`), số lượng yêu cầu (`quantity`) và ghi chú điều kiện (`conditionNote`). Nếu thủ tục gốc sau này có thay đổi checklist, hồ sơ đã tạo vẫn giữ nguyên yêu cầu đã chốt.

### 1. Khai báo giấy tờ minh chứng kèm thuộc tính
Người dân tải lên giấy tờ minh chứng cho hồ sơ thông qua `POST /api/v1/applications/{id}/supporting-documents`:
- Content-Type: `multipart/form-data`
- Các trường form data:
  - `File`: File tài liệu (PDF, PNG, JPG, ...).
  - `ChecklistId`: Guid của mục checklist trong hồ sơ cần liên kết.
  - `SubmissionType`: `NOP` (nộp bản chụp/bản điện tử) hoặc `XUAT_TRINH` (xuất trình khi đến nhận kết quả/đối chiếu).
  - `DocumentCopyType`: `ORIGINAL` (bản chính), `CERTIFIED_COPY` (bản sao chứng thực), `REGULAR_COPY` (bản chụp/sao thường).
  - `Quantity`: Số lượng bản đính kèm (mặc định là 1, tối thiểu 1).

### 2. Kiểm tra điều kiện nộp hồ sơ phía Server (Pre-submit Validation)
Khi nộp hồ sơ lần đầu (`POST /api/v1/applications/{id}/submit`) hoặc nộp lại sau bổ sung (`POST /api/v1/applications/{id}/resubmit`):
- Hệ thống gọi nội bộ sang `DocumentForm` (`GET /api/v1/applications/{id}/contents`) để xác minh thực tế:
  1. Với mục checklist là Biểu mẫu điện tử (`formTemplateId` có giá trị): Biểu mẫu phải ở trạng thái `Submitted` hoặc `ReadyForDownload`, file kết xuất DOCX phải tồn tại thực sự trong Blob Storage.
  2. Với mục checklist là Giấy tờ minh chứng đính kèm: Phải có tài liệu đính kèm liên kết đúng `ChecklistId`, file phải tồn tại thực sự trong Blob Storage, khớp loại hình thức `submissionType`, khớp loại bản sao `documentCopyType`, và tổng số lượng giấy tờ đính kèm phải đạt hoặc vượt số lượng yêu cầu `quantity`.
- Nếu thiếu giấy tờ hoặc file không tồn tại trong Blob Storage, hệ thống trả về mã `422 Unprocessable Entity` với ProblemDetails:
  - `code`: `"application.documents_incomplete"`
  - `missingChecklistIds`: Danh sách các Guid của mục checklist chưa đáp ứng điều kiện.
  Người dân không thể chỉ đánh dấu trạng thái checklist là `COMPLETED` ở client để vượt qua bước nộp hồ sơ.


## Luồng checklist – điền DOCX – nộp hồ sơ: những điểm cần làm đúng

1. Procedure Manager tạo FormTemplate và upload DOCX gốc trong DocumentForm.
   Khi cập nhật/xuất bản Procedure, khai báo `formDefinitions` với `formTemplateId`
   vừa tạo, `formCode` trùng `checklistId` cần điền đơn, `formType: DOCX_TEMPLATE`,
   `formName`, `quantity`, `isMandatory` và `caseCode` nếu có.
   API PUT checklist chỉ sửa checklist, không tự thêm liên kết FormTemplate.
   Dùng PUT toàn bộ Procedure hoặc API publish để lưu formDefinitions;
   giữ đủ các trường hiện có để tránh ghi đè mất dữ liệu.
2. Công dân tạo Application bằng POST `/api/v1/applications` với `procedureId`,
   `formData: {}`, `wardCode` hợp lệ lấy từ IAM; gửi `caseCode` nếu thủ tục có nhiều trường hợp.
   Thiếu/sai phường hoặc trường hợp trả 400. Lưu applicationId và các checklistId từ response 201.
   Hồ sơ giữ metadata checklist riêng: thứ tự, case, loại bản sao, nộp/xuất trình,
   số lượng và điều kiện. Chỉnh Procedure sau đó không sửa hồ sơ đã tạo.
3. Mở DOCX mẫu trong editor của FE hoặc Word, điền và xuất DOCX.
   POST `/api/v1/citizen/submissions/draft` (multipart) gồm File, TemplateId,
   ApplicationId, ChecklistId và ApplicantId của token. Đây là lưu file DOCX đã điền;
   API không tự tạo giao diện editor. Sai liên kết hoặc mẫu trả 400; hồ sơ khác chủ trả 404/403.
   PUT `/api/v1/citizen/submissions/{submissionId}/draft` lưu lại bản sửa.
4. POST `/api/v1/citizen/submissions/{submissionId}/submit` với JSON `applicantId`
   chốt đơn thành Submitted. Đây chưa phải nộp toàn bộ Application.
   PATCH checklist của Workflow với `status: COMPLETED` sau khi chốt đơn.
5. Với giấy tờ minh chứng, upload File và ChecklistId cùng SubmissionType,
   DocumentCopyType, Quantity vào endpoint supporting-documents của DocumentForm.
   Quantity là số bản người dân khai báo được file đại diện, không phải số trang PDF.
   Khai báo CERTIFIED_COPY không chứng minh file được chứng thực; cán bộ vẫn phải đối chiếu.
   XUAT_TRINH vẫn cần bản điện tử để nộp online theo luồng hiện tại; bản gốc đối chiếu tại quầy.
   Với biểu mẫu điện tử đúng template, một DOCX hoàn thành được dùng để in số bản yêu cầu.
6. GET `/api/v1/applications/{id}/contents` trên DocumentForm trả liên kết từng tài liệu
   qua checklistId, trạng thái, fileExists và thông tin khai báo giấy tờ.
   Nếu kho file không truy cập được, trả 503; thử lại khi Blob hoạt động.
   PATCH COMPLETED, POST submit và POST resubmit của Workflow đều kiểm tra evidence.
   422 `application.documents_incomplete` kèm missingChecklistIds: bổ sung file thật,
   đúng loại/số lượng, đúng template và chốt đơn rồi thử lại. FileUrl tự nhập không thay được evidence.
7. Cán bộ đúng phường nhận Application, ghi lỗi và yêu cầu bổ sung hoặc xác nhận sẵn sàng qua Workflow.
   Khi NEED_REVISION, công dân sửa DOCX/giấy tờ, chốt lại đơn và resubmit hồ sơ.
   Sau khi nộp/duyệt, người dân không được sửa file qua luồng ghi của DocumentForm.
8. Xuất PDF: duyệt một lần tại Workflow. Khi truy cập đơn hoặc xuất PDF,
   DocumentForm đọc trạng thái Workflow và tự đồng bộ đơn Submitted sang ReadyForDownload.
   Không cần gọi duyệt đơn riêng. Gọi POST `/api/v1/applications/{id}/generate-pdf`
   bằng multipart/form-data có SubmissionId, không đính kèm file thay thế.
   Cần Gotenberg và Blob hoạt động. Thiếu dịch vụ chuyển đổi trả 503, không trả PDF mẫu.


Trong Swagger dùng scheme HTTP Bearer, dán nguyên accessToken vào Authorize, không thêm
một tiền tố Bearer thứ hai. 401: token sai/hết hạn; 403: thiếu quyền. Không dùng ID mẫu cố định.
Các hồ sơ cũ giữ metadata null/quantity mặc định từ migration; không tự lấy cấu hình Procedure
mới để lấp lại và thay đổi yêu cầu lịch sử. Tích hợp HTTP giữa các service chưa phải giao dịch
phân tán nguyên tử; chưa đảm bảo chống mọi thao tác ghi đồng thời giữa hai service.

## Duyệt một lần tại Workflow và xuất PDF giấy tờ chuẩn bị (2026-10-14)

Mục này thay thế các hướng dẫn cũ yêu cầu duyệt đơn DocumentForm riêng.
Workflow quyết định trạng thái hồ sơ. DocumentForm đồng bộ khi truy cập (không phải worker
đẩy tức thì vào tất cả đơn): khi xác minh Workflow DOCUMENTS_READY, các đơn Submitted thuộc hồ sơ
được chuyển sang ReadyForDownload. Gọi lại an toàn; nếu mất kết nối hoặc chưa lưu được trạng thái,
trả 503 và thử lại. Không xuất PDF chỉ dựa vào trạng thái ReadyForDownload cũ trong DocumentForm.

### Cán bộ đọc hồ sơ đang thụ lý

GET `/api/v1/officer/applications/{id}` trên Workflow; không body, phản hồi kèm header `Cache-Control: no-store` (YarpGateway không cache và chuyển tiếp nguyên header). Cần Bearer token, permission `workflow.read`, vai trò `FRONT_DESK_OFFICER` hoặc `MANAGER` hiện tại từ IAM, cùng phường với hồ sơ (không phải hồ sơ do chính mình nộp). 200 trả `ApplicationDto` gồm `assignedOfficerId`, `assignmentVersion`, `status`, `checklist`, `formData`, `assignmentHistory` và lịch sử trạng thái. Sai phường hoặc hồ sơ của chính mình: 404; thiếu quyền: 403; IAM không khả dụng: 503. Cán bộ cùng phường xem được sau khi chuyển giao (chỉ đọc), nhưng mọi thao tác ghi tiếp theo chỉ dành cho cán bộ đang giữ `assignedOfficerId`.

DocumentForm dùng API này để xác minh cán bộ, không tin OfficerId trong body hoặc chỉ role token.
MANAGER/PROCEDURE_MANAGER/IT_ADMIN không được mặc nhiên thụ lý đơn của công dân bằng các API cán bộ.
Công dân chỉ đọc/ghi hồ sơ của mình. Không đổi cơ chế JWT; các service vẫn phải dùng cùng issuer/audience/key.

### Xem và ghi chú tài liệu

- GET `/api/v1/officer/submissions/{submissionId}/download-docx`: cán bộ đã được phân công
  lấy DOCX của hồ sơ đúng phường; 200 file, 404 không thuộc phạm vi, 409 đơn cũ chưa liên kết Workflow.
- PUT cùng đường dẫn `/annotate-docx`: multipart File DOCX, chỉ cán bộ thụ lý (`FRONT_DESK_OFFICER` không kiêm `MANAGER`) khi Workflow `UNDER_REVIEW`; có kiểm tra lại quyền thụ lý sau khi upload Blob trước khi lưu DB (nếu bị chuyển ca giữa chừng sẽ xóa blob mới upload và trả 403 `document.application_forbidden`).
  200 lưu thành công; 400 file sai; 403 `document.application_forbidden` khi mất quyền thụ lý; 409 sau duyệt/đóng hoặc không còn UNDER_REVIEW.
  Ghi chú Word không tự tạo lỗi OPEN trong Workflow. Dùng API comments của Workflow để ghi lỗi nghiệp vụ.
- GET `/api/v1/applications/{id}/supporting-documents` và
  GET `/api/v1/supporting-documents/{documentId}/download`: chủ hồ sơ hoặc cán bộ đang thụ lý
  được đọc. Upload và DELETE vẫn dành cho công dân, chỉ DRAFT/NEED_REVISION.

### Quyết định hồ sơ

Khuyến nghị FE gọi trực tiếp POST `/api/v1/officer/applications/{id}/confirm-readiness` trên Workflow,
không body. Quyền `workflow.readiness.confirm`, đúng người thụ lý; phải UNDER_REVIEW và không còn lỗi OPEN
ở phiên bản hiện tại. 200 trả ReviewResultDto; 403 sai người/phường; 409 trạng thái hoặc lỗi chưa xử lý.
Không cần gọi API confirm-readiness của DocumentForm sau đó.

Hai route DocumentForm cũ được giữ để tương thích đường dẫn, nhưng hành vi đã đổi:

- POST `/api/v1/officer/submissions/{submissionId}/confirm-readiness`, body `{}`: chuyển quyết định
  sang Workflow cho TOÀN BỘ hồ sơ liên kết, sau đó đồng bộ đơn. Không duyệt riêng một tờ khai.
- POST `/api/v1/officer/submissions/{submissionId}/request-revision`, body `{"comment":"Lý do"}`:
  chuyển yêu cầu bổ sung sang Workflow. Cần lỗi OPEN ở phiên bản hiện tại và quyền
  `workflow.revision.request`; người dân sửa file khi Workflow NEED_REVISION rồi chốt đơn/resubmit.
- Response thành công của hai route cũ là 200 `{submissionId, message}`. FE phải tải lại trạng thái
  hồ sơ/đơn, không dựa vào SaveSubmissionResultDto cũ. Cùng quyết định đã được Workflow áp dụng
  sẽ trả thành công khi gọi lại; không ghi thêm lịch sử lần hai. OfficerId nếu gửi phải trùng token.
- 409 `document.workflow_review_failed`: kiểm tra Workflow, lỗi OPEN và quyền thụ lý;
  503: chưa xác nhận được kết quả, GET lại trạng thái trước khi thử lại.

### Xuất và tải PDF

POST `/api/v1/applications/{id}/generate-pdf` trên DocumentForm nhận multipart:
`SubmissionId` bắt buộc, `DocumentType` tùy chọn (mặc định ORIGINAL_SUBMISSION).
Không gửi File mới: backend dùng DOCX đã lưu. Cần chủ hồ sơ hoặc cán bộ đang thụ lý,
Workflow DOCUMENTS_READY và đơn hợp lệ đã chốt. 200 trả GeneratedDocumentDto có `id` dùng để tải PDF,
và `submissionId` chỉ định chính xác đơn gốc đã kết xuất.
Mỗi cặp `(submissionId, documentType)` giữ một bản PDF hiệu lực cho mỗi lần xác nhận sẵn sàng (`ReviewedAt`): gọi lại khi chưa có chỉnh sửa/xác nhận mới sẽ trả về **200** cùng `GeneratedDocumentDto` hiện có mà không render hay tạo dòng trùng (vẫn nâng cấp QR cũ sang `/pdf-redirect` nếu cần); khi cán bộ yêu cầu sửa và xác nhận sẵn sàng lại (`ReviewedAt` mới hơn) hoặc file Blob bị mất, BE sẽ render bản PDF mới; không ghi đè PDF của đơn khác trong cùng Application.

GET `/api/v1/applications/{id}/generated-documents` lấy danh sách PDF kết xuất của hồ sơ; hỗ trợ lọc theo `?submissionId={guid}` để lấy đúng file của đơn tương ứng.
Mỗi phần tử trong danh sách trả về chứa `id`, `applicationId`, `submissionId`, `documentType`, `pdfBlobUrl` và `createdAtUtc`.
GET `/api/v1/generated-documents/{documentId}/download` tải PDF. Cả hai đều kiểm tra quyền/phường
và trạng thái DOCUMENTS_READY qua Workflow. Không chia sẻ trực tiếp URL Blob private với người không có quyền.

- 409 `document.application_not_ready`: chờ xác nhận giấy tờ sẵn sàng; không cố duyệt riêng đơn để vượt điều kiện.
- 404: sai hồ sơ/tài liệu hoặc ngoài phạm vi thụ lý.
- 503 `document.pdf_render_failed`: Gotenberg thiếu cấu hình/mất kết nối/chuyển đổi lỗi;
  khôi phục dịch vụ rồi thử lại. Không còn fallback PDF mẫu.
- 503 `document.workflow_unavailable`/`document.sync_unavailable`: khôi phục kết nối và tải lại.
- Comment nội bộ bị loại khỏi bản DOCX dùng để chuyển PDF; file DOCX gốc không bị sửa.
- Bản in PDF giấy tờ chuẩn bị được tự động đóng dấu mã QR tra cứu (TASK-22, TASK-23) ở cuối văn bản căn lề phải kích thước 3.5cm x 3.5cm. Mã QR chứa URL tra cứu hồ sơ chính thức qua Gateway (`/api/v1/applications/{id}`).

### Tra cứu `submissionId` của hồ sơ cho Cán bộ một cửa (TASK-25 / Gaps 1 & 2)

Để cán bộ có thể gọi các API thao tác đơn DOCX (`download-docx`, `annotate-docx`, `request-revision`, `confirm-readiness`), cán bộ cần biết `submissionId` của đơn:

#### 1. Lấy toàn bộ đơn và tài liệu minh chứng của hồ sơ
- **Endpoint**: `GET /api/v1/applications/{applicationId}/contents`
- **Mục đích**: Lấy thông tin tất cả đơn điện tử (kèm `id` chính là `submissionId`) và giấy tờ minh chứng thuộc hồ sơ.
- **Ai dùng**: Công dân chủ hồ sơ hoặc Cán bộ một cửa đang thụ lý hồ sơ (`DocumentUser` policy).
- **Kết quả thành công (200 OK)**: `ApplicationContentsDto` chứa danh sách `submissions` và `supportingDocuments`. Trong đó `submissions[i].id` chính là `submissionId`.

#### 2. Lấy danh sách đơn điện tử của hồ sơ dành riêng cho Cán bộ
- **Endpoint**: `GET /api/v1/officer/submissions/by-application/{applicationId}`
- **Mục đích**: Cán bộ một cửa lấy danh sách chi tiết các đơn người dân đã điền cho hồ sơ để lấy `submissionId`, trạng thái, thời gian nộp và ghi chú.
- **Ai dùng**: Cán bộ một cửa (`FRONT_DESK_OFFICER`). **Từ 25/11/2026 (DOC-READ-WARD-01):** cán bộ cùng phường xem được (chỉ đọc) cả hồ sơ chưa nhận xử lý hoặc do cán bộ khác thụ lý, miễn hồ sơ đã gửi (không phải bản nháp) và không phải hồ sơ của chính mình. Áp dụng cho mọi đường đọc tài liệu dùng chung (`contents`, xem/tải giấy tờ, tải tờ khai, PDF đã sẵn sàng). Thao tác ghi (nhận xét trong DOCX, yêu cầu bổ sung, xác nhận) vẫn chỉ cán bộ thụ lý. Dùng cho chế độ "Chỉ xem" của trang xử lý hồ sơ — trước đây trả 403 `document.application_forbidden`.
- **Kết quả thành công (200 OK)**: Danh sách `UserSubmissionSummaryDto[]` gồm:
  - `id`: submissionId của đơn điện tử.
  - `templateId`: Mẫu biểu DOCX gốc.
  - `applicationId`: ID hồ sơ.
  - `checklistId`: Mục thành phần hồ sơ tương ứng.
  - `applicantId`: ID công dân nộp đơn.
  - `fileName`, `fileSizeBytes`, `status`: Trạng thái đơn (`Submitted`, `ReadyForDownload`, `Draft`, v.v.).
  - `officerComment`: Ghi chú cán bộ nếu có.
- **Lỗi thường gặp & Phục hồi**:
  - `401 Unauthorized`: Chưa đăng nhập hoặc token hết hạn.
  - `403 Forbidden`: Người gọi không có role `FRONT_DESK_OFFICER` hoặc không thuộc phạm vi xử lý hồ sơ.
  - `404 Not Found`: Không tìm thấy hồ sơ tương ứng trong hệ thống Workflow.

### Tra cứu và tải Mã QR hồ sơ đã xác nhận sẵn sàng (TASK-22 / TASK-23)

Mã QR tham chiếu được tạo khi kết xuất PDF lần đầu cho hồ sơ DOCUMENTS_READY và lưu trữ trong bảng `document.approved_qrs`.

#### 1. Lấy thông tin mã QR tra cứu
- **Endpoint**: `GET /api/v1/applications/{applicationId}/approved-qr`
- **Mục đích**: Lấy URL tra cứu và metadata mã QR của hồ sơ hành chính đã được xác nhận sẵn sàng.
- **Ai dùng**: Công dân nộp hồ sơ hoặc Cán bộ một cửa đang thụ lý hồ sơ.
- **Khi nào và cách gọi**: Sau khi hồ sơ đạt trạng thái `DOCUMENTS_READY` tại Workflow. Gửi request kèm Header `Authorization: Bearer <token>`.
- **Kết quả thành công (200 OK)**:
  ```json
  {
    "id": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
    "applicationId": "d9cd5161-1c1e-43d6-af1a-e3411fb34af5",
    "submissionId": "8b3e27a4-8b55-4a62-a46e-27b43e94f0fa",
    "qrCodeValue": "https://wardmate-gateway.../api/v1/applications/d9cd5161-1c1e-43d6-af1a-e3411fb34af5",
    "generatedAt": "2026-10-15T15:42:30Z"
  }
  ```
- **Lỗi thường gặp & Phục hồi**:
  - `401 Unauthorized`: Token không hợp lệ hoặc hết hạn. Đăng nhập lại để lấy token mới.
  - `403 Forbidden` (`document.application_forbidden`): Người gọi không phải chủ hồ sơ hoặc không phải cán bộ được phân công.
  - `404 Not Found` (`document.qr_not_found`): từ 09/11/2026 gần như không còn xảy ra vì API tự tạo QR khi hồ sơ đã sẵn sàng. Nếu gặp, gọi lại một lần; vẫn lỗi thì báo BE kèm traceId.
- **Ghi chú 09/11/2026**: QR được tạo ngay khi hồ sơ `DOCUMENTS_READY`/`OFFICIALLY_RECEIVED`, không cần gọi `generate-pdf` trước. `submissionId` có thể là `null` khi thủ tục chỉ có giấy tờ đính kèm. Quét QR của hồ sơ chưa xuất PDF: từ 25/11/2026 (DOC-QR-07) trang pdf-redirect hiện trang xác minh HTML thay vì JSON 404 (xem mục pdf-redirect).
  - `409 Conflict` (`document.application_not_ready`): Hồ sơ chưa đạt trạng thái DOCUMENTS_READY. Chờ cán bộ xác nhận giấy tờ sẵn sàng trước.

#### 2. Tải file ảnh PNG của Mã QR tra cứu
- **Endpoint**: `GET /api/v1/applications/{applicationId}/approved-qr/image`
- **Mục đích**: Tải trực tiếp file hình ảnh PNG của mã QR để hiển thị lên giao diện web, in ấn tại quầy hoặc gửi cho người dân quét tra cứu.
- **Ai dùng**: Công dân nộp hồ sơ hoặc Cán bộ một cửa.
- **Khi nào và cách gọi**: Sau khi hồ sơ đạt trạng thái `DOCUMENTS_READY`. Gửi GET request kèm Header `Authorization: Bearer <token>`.
- **Kết quả thành công (200 OK)**: File nhị phân `image/png`, tên file `qr-{applicationId}.png`.
- **Lỗi & Phục hồi**: Tương tự như endpoint lấy thông tin (401, 403, 404, 409).

### Cập nhật API Mới — 19/10/2026 (TASK-OFFICER-LIST-QR-LOOKUP)

#### 1. Danh sách Tổng hợp Toàn bộ Hồ sơ của Phường (Cán bộ một cửa)
- **Endpoint**: `GET /api/v1/officer/applications`
- **Mục đích**: Cung cấp danh sách tổng hợp toàn bộ hồ sơ thuộc phường của cán bộ đang đăng nhập, thay vì chỉ xem được danh sách chờ (`pending`). Hỗ trợ xem lịch sử các hồ sơ đã duyệt, bị từ chối, cần sửa đổi hoặc đang xử lý.
- **Ai dùng**: Cán bộ một cửa hoặc Manager có `workflow.queue.read`.
- **Khi nào và cách gọi**: Gửi `GET` request kèm Bearer Token của cán bộ.
  - Query parameters hỗ trợ:
    - `status`: Lọc theo trạng thái hồ sơ (VD: `APPROVED`, `NEED_REVISION`, `SUBMITTED`, `UNDER_REVIEW`, `REJECTED`). Hỗ trợ truyền nhiều trạng thái cách nhau bởi dấu phẩy, ví dụ: `status=DOCUMENTS_READY,NEED_REVISION` hoặc `status=SUBMITTED,UNDER_REVIEW`.
    - `procedureId`: UUID của thủ tục hành chính.
    - `applicationCode`: Tìm kiếm theo mã số hồ sơ (tìm tương đối chứa chuỗi).
    - `submittedFrom`, `submittedTo`: Khoảng thời gian nộp hồ sơ (ISO 8601).
    - `page` (mặc định 1), `pageSize` (mặc định 20, tối đa 100).
- **Kết quả thành công (200 OK)**:
  ```json
  {
    "items": [
      {
        "id": "b1ff2814-ba88-4dd8-b539-4dcb05e9c2e9",
        "applicationCode": "HS-20261015-001",
        "procedureId": "3fa85f64-5717-4562-b3fc-2c963f66afa6",
        "procedureTitle": "Đăng ký khai sinh",
        "status": "DOCUMENTS_READY",
        "createdAt": "2026-10-15T08:00:00Z",
        "submittedAt": "2026-10-15T08:30:00Z",
        "wardCode": "W01",
        "assignedOfficerId": null
      }
    ],
    "page": 1,
    "pageSize": 20,
    "total": 1
  }
  ```
- **Lỗi thường gặp & Phục hồi**:
  - `401 Unauthorized`: Thiếu Bearer Token hoặc token hết hạn.
  - `403 Forbidden`: Thiếu role FD/Manager hoặc permission `workflow.queue.read`; chưa gán phường thì danh sách rỗng.

#### 2. Mở Trực Tiếp File PDF khi Quét Mã QR — Endpoint Mới (23/10/2026)
- **Endpoint**: `GET /api/v1/public/applications/{applicationId}/pdf-redirect`
- **Mục đích**: Khi người dùng quét mã QR in trên giấy tờ, trình duyệt/camera sẽ redirect thẳng đến file PDF mới nhất của hồ sơ đó. Không cần đăng nhập, không hiển thị JSON — người dùng mở thẳng PDF.
- **Ai dùng**: Bất kỳ ai quét mã QR (người dân, cơ quan xác minh, cán bộ).
- **Cách hoạt động**:
  1. Camera quét QR → URL `https://gateway/api/v1/public/applications/{id}/pdf-redirect`
  2. Backend kiểm tra toàn bộ các file PDF đã kết xuất của hồ sơ:
     - **Nếu hồ sơ có 1 đơn:** Trả về SAS URL của file PDF đó.
     - **Nếu hồ sơ có từ 2 đơn trở lên:** Backend tự động gọi Gotenberg Engine (`/forms/pdfengines/merge`) để ghép nối tiếp tất cả các đơn thành **1 file PDF duy nhất trọn bộ** (loại `COMBINED_APPLICATION`, lưu vào Azure Blob và tái sử dụng cho các lần quét sau).
  3. Tạo **SAS URL ngắn hạn 15 phút** trỏ đến file PDF (hoặc bản gộp) trên Azure Blob Storage.
  4. Trả về `302 Found` redirect → trình duyệt/camera tự động mở toàn bộ file PDF.
- **Kết quả thành công (302 Found)**: Header `Location` chứa SAS URL Azure Blob. Trình duyệt tự redirect, người dùng thấy/tải PDF.
- **Không có PDF (từ 25/11/2026, DOC-QR-07)**: thủ tục chỉ có giấy tờ (không có tờ khai Word), PDF chưa xuất hoặc tệp PDF đã mất → **200 `text/html`**: trang "Mã QR hợp lệ" tiếng Việt gồm mã tham chiếu, thời điểm cấp mã (giờ Việt Nam), lưu ý "đối chiếu trực tiếp giấy tờ gốc" và câu "không phải văn bản phê duyệt". Trang không hiện họ tên hay giấy tờ của công dân. Không tìm thấy mã QR → **404 `text/html`** trang "Không tìm thấy hồ sơ". Trước đây cả hai trường hợp trả JSON 404 (`qr.pdf_not_found`, `qr.not_found`, `qr.pdf_blob_missing`) mở thẳng trên điện thoại người quét.
- **Lỗi thường gặp & Phục hồi**:
  - `400` (`qr.invalid_application_id`): ApplicationId là GUID rỗng.
  - `429` (`qr.rate_limited`, từ 10/11/2026): một IP gọi các API `/api/v1/public/*` quá 30 lần/phút (cấu hình `PublicQr:MaxRequestsPerMinutePerIp`). Đợi một phút rồi quét lại.

#### 3. Tra cứu Thông Tin Hồ Sơ bằng Mã QR (legacy — trả JSON)
- **Endpoint**: 
  - `GET /api/v1/public/qr-lookup?token={token}` hoặc `GET /api/v1/public/qr-lookup?applicationId={applicationId}`
  - `GET /api/v1/public/qr-lookup/{token}`
- **Mục đích**: Tra cứu thông tin và tính hợp lệ hồ sơ qua QR — trả về JSON thay vì redirect PDF. Dùng khi FE cần hiển thị thông tin chi tiết.
- **Ai dùng**: Công chúng, người quét mã QR, ứng dụng cần dữ liệu JSON.
- **Kết quả thành công (200 OK)**:
  ```json
  {
    "applicationId": "b1ff2814-ba88-4dd8-b539-4dcb05e9c2e9",
    "submissionId": "f47ac10b-58cc-4372-a567-0e02b2c3d479",
    "qrCodeValue": "https://wardmate-gateway.bravetree-f6485744.japaneast.azurecontainerapps.io/api/v1/public/applications/b1ff2814-ba88-4dd8-b539-4dcb05e9c2e9/pdf-redirect",
    "generatedAt": "2026-10-23T08:00:00Z",
    "status": "READYFORDOWNLOAD",
    "documentName": "Tờ khai đăng ký khai sinh",
    "isValid": true,
    "message": "Mã QR hợp lệ: giấy tờ của hồ sơ này do WardMate cấp và đã được cán bộ kiểm tra đầy đủ. Đây không phải văn bản phê duyệt hay kết quả giải quyết thủ tục hành chính."
  }
  ```
- **`status` (từ 10/11/2026, DOC-QR-06b)**: trạng thái đơn trong DocumentForm viết hoa (thường là `READYFORDOWNLOAD`); hồ sơ chỉ có giấy tờ đính kèm (`submissionId: null`) trả `DOCUMENTS_READY`. Trước đây mặc định `APPROVED` — sai nghiệp vụ vì `DOCUMENTS_READY` không phải phê duyệt. FE không hiển thị chữ "đã phê duyệt"; hiển thị `message`.
- **Cách khớp mã (DOC-QR-06a)**: `token` phải là GUID hồ sơ/đơn, URL QR chứa GUID (`.../applications/{id}/pdf-redirect` hoặc QR cũ `...?applicationId={id}`), hoặc đúng nguyên chuỗi `qrCodeValue`. Chuỗi con không còn khớp. Token dài hơn 2.048 ký tự → 400 `qr.token_too_long`.
- **Lỗi thường gặp & Phục hồi**:
  - `400 Bad Request` (`qr.token_required`): Chưa truyền token hoặc applicationId.
  - `404 Not Found` (`qr.not_found`): Mã QR không khớp với bất kỳ hồ sơ nào trong hệ thống.
  - `429` (`qr.rate_limited`): quá 30 lần/phút từ một IP; đợi một phút.

#### 3. Cơ chế tương thích ngược khi quét QR cũ (`GET /api/v1/applications/{id}`)
- **Endpoint**: `GET /api/v1/applications/{id}`
- **Mục đích**: Đối với các tài liệu PDF đã in/tải trước đây có nhúng mã QR chứa URL `/api/v1/applications/{id}`, khi người dân dùng camera điện thoại quét (không kèm Header `Authorization`), hệ thống tự động trả về `302 Found` Redirect chuyển hướng sang `GET /api/v1/public/qr-lookup?applicationId={id}` để hiển thị kết quả kiểm tra tính hợp lệ mà không báo lỗi 401/403.
- **Ai dùng**: Bất kỳ người quét mã QR cũ nào.
- **Khi có Bearer token**: API vẫn hoạt động bình thường, trả về chi tiết `ApplicationDto` cho chủ hồ sơ hoặc cán bộ thụ lý.

### Cấu hình và trình tự đối soát quy trình QR
Trình tự: tạo hồ sơ/đơn → chốt đơn → COMPLETED checklist → submit hồ sơ → cán bộ assign
→ xem/ghi chú → tạo comment OPEN và request-revision nếu cần → dân sửa/chốt/resubmit
→ cán bộ assign lại → confirm-readiness Workflow → **generate-pdf** sinh QR vào `approved_qrs` trỏ tới `/api/v1/public/applications/{id}/pdf-redirect`
→ dân/cán bộ generate-pdf (kết xuất bản PDF sạch, không dán mã QR lên mặt giấy tờ; mã QR được lưu DB phục vụ tra cứu số) → download PDF hoặc **quét QR → mở thẳng PDF** (302 redirect, không cần đăng nhập).

> **QR cũ** (sinh trước 23/10/2026) chứa URL `/api/v1/public/qr-lookup?applicationId={id}` vẫn hoạt động và trả JSON hợp lệ. Khi gọi `generate-pdf` lần tiếp theo cho cùng hồ sơ, QR sẽ tự động được regenerate sang URL `/pdf-redirect` mới.
Kiểm tra âm: cán bộ khác phường/cùng phường chưa phân công, giả OfficerId, xuất trước duyệt,
sửa sau duyệt, Workflow hoặc Gotenberg mất kết nối. Các trường hợp này không được trả file chính thức mới.




### Bàn giao triển khai luồng giấy tờ sẵn sàng — 17/10/2026

Đây là thay đổi hợp đồng API. Tạm dừng thao tác kiểm tra hồ sơ khi chuyển phiên bản: áp dụng migration Workflow `20261016154813_DocumentReadiness` và IAM `20261016154952_WorkflowReadinessPermission`, rồi đưa các bản mới Workflow, DocumentForm, AnalyticsSystem và IAM vào hoạt động đồng bộ. Không để API approve cũ phục vụ khi quyền approve đã bị gỡ. Chưa áp dụng các migration này lên Azure trong phiên sửa code.

FE đổi nút thành “Xác nhận giấy tờ sẵn sàng”, gọi POST /api/v1/officer/applications/{id}/confirm-readiness không body. Dùng trạng thái DOCUMENTS_READY và documentsReadyAt, quyền workflow.readiness.confirm. Khi hoàn tất, hiển thị hướng dẫn tải giấy tờ và đến phường; không hiển thị kết quả giải quyết thủ tục. Workflow lấy quyền hiện hành từ IAM mỗi request; đăng nhập lại/refresh giúp menu FE cập nhật claims.

Kiểm thử Docker trước khi deploy: tạo hồ sơ → điền form/đính kèm → submit → cán bộ đúng phường nhận hồ sơ → yêu cầu bổ sung → công dân sửa/nộp lại → cán bộ kiểm tra và xác nhận → công dân xuất/tải PDF. Kiểm tra thêm hồ sơ khác phường, cán bộ chưa được phân công, nhận xét OPEN, checklist thiếu, file mất và thao tác sửa sau DOCUMENTS_READY. Build thành công chưa thay thế kiểm thử tích hợp này.


## TASK-25/27 — Kiểm tra thông báo realtime và RabbitMQ (17/10/2026)

### Phạm vi và cấu hình

Không bổ sung REST endpoint trong lần này. FE dùng Hub /hubs/notifications và các method GetNotifications(page, pageSize), GetUnreadCount(), MarkRead(notificationId). ReceiveNotification và UpdateUnreadCount là callback server gọi FE. Lỗi method là SignalR invocation error, không phải ProblemDetails. JWT hết hạn cần lấy access token mới rồi reconnect.

Workflow và AnalyticsSystem phải cùng RabbitMq__Host, Port, User, Password, VirtualHost, UseTls và RabbitMq__Enabled=true. AnalyticsSystem cần Notifications__WorkersEnabled=true, ConnectionStrings__NotificationsDatabase và Iam__BaseUrl. Notifications__ServiceKey phải khớp cấu hình IAM (ít nhất 32 ký tự), không đặt vào FE. JWT issuer/audience/key phải khớp IAM; CORS cho đúng origin FE. Giữ Email__Enabled=false và Sms__Enabled=false. Không gửi secret trong log/chat.

Áp dụng migration WorkflowNotificationOutbox trên DB Workflow và InitialNotifications/ReliableNotificationDelivery trên DB Notifications trước khi bật workers. Dùng một replica AnalyticsSystem và một revision phục vụ tại một thời điểm: hiện chưa có SignalR backplane. /health hiện chỉ xác nhận tiến trình, không chứng minh RabbitMQ/IAM/database hoặc chuỗi gửi thông báo hoạt động.

### Kiểm thử bằng tài khoản thử nghiệm

1. Mở hai phiên công dân và cán bộ đúng phường; kết nối Hub với token tương ứng. Khi kết nối, server gửi UpdateUnreadCount. Sau reconnect FE gọi lại GetNotifications(1,20) và GetUnreadCount(), gộp thông báo theo id để chống hiển thị trùng.
2. Công dân nộp hồ sơ: công dân nhận thông báo nộp thành công; cán bộ có quyền queue ở đúng phường nhận thông báo có hồ sơ cần tiếp nhận. Cán bộ phường khác không nhận.
3. Cán bộ nhận hồ sơ, thêm nhận xét, yêu cầu bổ sung, rồi xác nhận DOCUMENTS_READY sau khi bổ sung: công dân nhận các cập nhật tương ứng. Notification chỉ là đường dẫn hỗ trợ; quyền mở hồ sơ vẫn do Workflow kiểm tra.
4. Gọi MarkRead(id) từ công dân: bộ đếm cập nhật trên những connection hợp lệ, gọi lại không thay readAt. Dùng tài khoản khác gọi cùng id phải báo không tìm thấy.
5. Ngắt trình duyệt, tạo sự kiện, kết nối lại: danh sách vẫn có thông báo. Delivery Sent không phải xác nhận trình duyệt đã nhận; đây không phải cơ chế push exactly-once.
6. Trên môi trường thử riêng, tạm dừng RabbitMQ rồi đổi trạng thái hồ sơ: nghiệp vụ vẫn lưu cùng outbox. Khi RabbitMQ trở lại, sự kiện được gửi. Giao lại cùng EventId chỉ có một inbox và một notification mỗi người/kênh; không tạo id mới khi replay.
7. Tạm dừng IAM: inbox/delivery lỗi được retry; khôi phục rồi kiểm tra tiếp tục xử lý. Sau 10 lần lỗi chuyển Dead, không tự chạy lại mãi. Lỗi lưu Inbox rollback phần notification/delivery trước khi lưu lần thử tiếp theo. Nếu DB cũng hỏng thì chưa thể ghi số lần retry, phải khôi phục DB trước.
8. Đổi phường/quyền hoặc khóa tài khoản: connection cũ bị ngắt khi tái xác minh (mặc định 15 giây, cấu hình 5–300 giây); trước khi gửi realtime cũng kiểm tra lại connection. Mở lại chỉ nhận dữ liệu theo quyền/phường mới.

### Kiểm tra hàng đợi bằng SQL chỉ đọc

Chạy trên DB Workflow:

```sql
SELECT count(*) AS unpublished, min(created_at) AS oldest_pending
FROM workflow_outbox WHERE published_at IS NULL;
SELECT id, attempts, last_error, next_attempt_at
FROM workflow_outbox WHERE published_at IS NULL
ORDER BY created_at LIMIT 20;
```

Chạy trên DB Notifications (các cột Inbox/Delivery giữ tên PascalCase):

```sql
SELECT "State", count(*) FROM notification_inbox GROUP BY "State";
SELECT "Channel", "State", count(*) FROM notification_deliveries GROUP BY "Channel", "State";
SELECT "Id", "Attempts", "ErrorCode", "NextAttemptAt"
FROM notification_inbox WHERE "State" = 'Dead';
SELECT "Id", "NotificationId", "Attempts", "ErrorCode"
FROM notification_deliveries WHERE "State" = 'Dead';
SELECT source_event_id, recipient_user_id, channel, count(*)
FROM notifications WHERE source_event_id IS NOT NULL
GROUP BY source_event_id, recipient_user_id, channel HAVING count(*) > 1;
```

Truy vấn cuối phải không có dòng. Đối chiếu EventId với inbox.Id và notifications.source_event_id. Log lỗi mới ghi EventId/DeliveryId, attempt và state, không ghi nội dung hồ sơ.

### Phục hồi sự kiện lỗi

Sửa nguyên nhân trước (IAM/service key/DB), sau đó người vận hành mới reset đúng một bản ghi Dead được đối soát về Pending, Attempts=0, NextAttemptAt=now(), ErrorCode=NULL trong DB tương ứng. Giữ nguyên Id/Payload; không xóa notification đã lưu và không reset toàn bảng. Delivery chỉ reset bản IN_APP cần thiết; có thể gửi realtime lặp nên FE deduplicate theo notification id. Sự kiện sai JSON/hợp đồng vào RabbitMQ queue wardmate.notifications.workflow.v1.dead: không redrive nguyên trạng khi chưa sửa nguyên nhân. Chưa có API quản trị replay trong bản này.

Các bước trên là checklist kiểm thử cần thực hiện trên môi trường chạy; build không xác nhận các ca này đã pass.


## Chặng 1 P0 — Phạm vi cán bộ/Manager và đổi mật khẩu (21/10/2026)

### GET /api/v1/officer/applications

FD/Manager có workflow.queue.read dùng để xem lịch sử hồ sơ phường mình. Bearer bắt buộc; phường lấy từ IAM hiện hành, không lấy phường do client gửi. Query: status (đơn hoặc danh sách phân cách dấu phẩy), procedureId, applicationCode (tìm chuỗi con), submittedFrom/submittedTo, page=1, pageSize=20 (tối đa100). status lọc theo giá trị đang lưu, không phân biệt hoa/thường; giá trị chưa tồn tại trả danh sách rỗng. Loại hồ sơ do chính người xem nộp; muốn xem hồ sơ riêng dùng API công dân.

200 trả { items, page, pageSize, total }, mỗi item thêm assignedOfficerId nullable. FE dùng null để hiển thị “Chưa phân công”. Danh sách tổng hợp chuẩn hóa page tối thiểu1 và pageSize trong1..100 theo logic sẵn có; token sai401, thiếu quyền/role403. Chưa có phường trả danh sách rỗng; Admin cần gán phường cho tài khoản. Không đổi tên total thành totalCount.

### GET /api/v1/officer/applications/pending

Vẫn lọc SUBMITTED/UNDER_REVIEW, query và phân trang hiện có. FD thấy hồ sơ chưa giao hoặc giao cho mình; Manager có workflow.queue.read thấy các hồ sơ pending của phường để giám sát. Response items thêm assignedOfficerId; không mở quyền assign cho Manager.

### GET /api/v1/officer/applications/{id}

FD hoặc Manager có workflow.read xem chi tiết bất kỳ hồ sơ cùng phường, trừ hồ sơ tự nộp; không còn yêu cầu người xem là assignedOfficerId. 200 trả ApplicationDto. Không có role/phường403, khác phường/tự nộp/không tồn tại404. Dùng API công dân cho hồ sơ riêng. Cán bộ khác người thụ lý được xem nhưng không được sửa. Manager không được assign, thêm comment, request-revision, confirm-readiness dù có permission tương ứng; tài khoản đồng thời Manager+FD cũng chỉ đọc nghiệp vụ cán bộ.

### POST /api/v1/users/me/change-password

Mọi người dùng đăng nhập bằng Bearer dùng để đổi mật khẩu của chính mình trong phần tài khoản. Không dùng cho quên mật khẩu hoặc đổi hộ người khác.

```json
{ "currentPassword": "MatKhauCu123!", "newPassword": "MatKhauMoi456!", "confirmNewPassword": "MatKhauMoi456!" }
```

Mật khẩu mới tối thiểu8 ký tự, gồm hoa, thường, số, ký tự đặc biệt; tối đa72 byte UTF-8. 200 trả { message: "Đổi mật khẩu thành công. Vui lòng đăng nhập lại." }. FE xóa access token hiện tại, quay về đăng nhập; toàn bộ refresh token cũ đã bị thu hồi. Access token cũ không bị vô hiệu ngay và có thể dùng tới khi hết hạn. Không hiển thị rằng đã đăng xuất tức thì mọi thiết bị.

400 validation_failed khi dữ liệu sai (xem errors theo trường); 400 iam.current_password_invalid nếu mật khẩu hiện tại sai; 400 iam.password_unchanged nếu dùng lại mật khẩu; 401 khi Bearer/tài khoản không hợp lệ; 409 iam.concurrent_update nếu tài khoản thay đổi đồng thời, đăng nhập lại rồi thử. Không lưu mật khẩu vào log/localStorage. API này dùng Bearer, không xác thực bằng refresh cookie, không yêu cầu CSRF header của endpoint refresh. Body quá4096 byte bị từ chối413.

### Triển khai và xác nhận P0

Áp dụng migration IAM 20261021090000_ManagerWorkflowReadScope để Manager có hai permission đọc. Workflow tiếp tục xác minh quyền hiện hành qua IAM; FE refresh/login để đồng bộ menu. Đưa IAM, Workflow và Gateway bản mới vào môi trường test. Xác nhận FD B đọc hồ sơ FD A cùng phường được nhưng không sửa; khác phường/tự nộp bị chặn; Manager đọc được nhưng POST thao tác403; danh sách có assignedOfficerId thật. Kiểm tra đổi mật khẩu sai/không khớp/yếu/đúng, login mật khẩu cũ thất bại, mới thành công, refresh token cũ thất bại. Chưa triển khai P1/P2.

## Chặng 2 P1 — API bổ sung ngày 21/10/2026

### Tiếp nhận hồ sơ giấy tại quầy

`POST /api/v1/officer/applications/{id}/officially-received`

Cán bộ đang thụ lý gọi sau khi người dân đến phường và đã đối chiếu giấy tờ. Cần Bearer, role FRONT_DESK_OFFICER và permission `workflow.receipt.confirm`; Manager chỉ đọc, kể cả tài khoản có thêm role cán bộ. Hồ sơ phải cùng phường, được giao cho cán bộ này và không do chính cán bộ nộp.

```json
{
  "paperDossierVerified": true,
  "notes": "Đã đối chiếu bộ hồ sơ giấy tại quầy",
  "appointmentDate": "2026-11-23T09:00:00Z"
}
```

Ngày hẹn có thể bỏ trống/null, nếu có phải không nằm trong quá khứ; ghi chú tối đa 4.000 ký tự. Body tối đa 16 KiB. Chỉ nhận hồ sơ DOCUMENTS_READY. Thành công 200 trả `applicationId`, `status: OFFICIALLY_RECEIVED`, `receiptNumber`, `receivedAt`, `appointmentDate`. Số biên nhận dạng BN-ngày UTC-GUID hồ sơ; đây là số hệ thống sinh, không đồng bộ số biên nhận của hệ thống hành chính bên ngoài.

Sai dữ liệu trả400; thiếu đăng nhập401; sai quyền/phường/người thụ lý403; không có hồ sơ404; chưa sẵn sàng hoặc gọi lại sau tiếp nhận409. Khi409, tải lại chi tiết hồ sơ trước khi thao tác. Không dùng API này để phê duyệt kết quả hành chính. Hồ sơ sau tiếp nhận vẫn được tải tài liệu nhưng không sửa nội dung.

### Công dân hủy hồ sơ tiền kiểm

`POST /api/v1/applications/{id}/cancel`

Chủ hồ sơ có Bearer và `workflow.cancel` gọi khi không muốn tiếp tục hồ sơ DRAFT hoặc NEED_REVISION. Không cần body. Thành công200 trả ApplicationDto với status CANCELLED và lưu lịch sử; dữ liệu không bị xóa. Hồ sơ không thuộc mình/không tồn tại trả404; thiếu quyền403; trạng thái khác hoặc hủy lần hai409. Đọc lại hồ sơ khi gặp409. Không thể hủy bằng API này sau khi đã nộp hoặc đã sẵn sàng.

### Đăng nhập và refresh cho React Native

`POST /api/v1/auth/login`: giữ body đăng nhập hiện có, thêm header `X-Client-Type: Mobile`. Thành công200 có thêm `refreshToken` trong JSON, không ghi cookie. Lưu refresh token trong kho bảo mật của thiết bị; không log hoặc đưa vào URL.

`POST /api/v1/auth/refresh-token`: cũng gửi header Mobile và body:

```json
{ "refreshToken": "TOKEN_DANG_LUU_TREN_THIET_BI" }
```

Thành công200 trả cặp token mới; thay refresh token cũ ngay vì token chỉ dùng một lần. Thiếu/sai/hết hạn token trả401: yêu cầu đăng nhập lại; không gửi nhiều refresh đồng thời. Login/refresh giới hạn body4096 byte. `POST /api/v1/auth/revoke-token` trên Mobile dùng cùng body và header, kèm Bearer; thành công204, ứng dụng xóa token cục bộ.

Web không gửi header Mobile: tiếp tục dùng HttpOnly cookie và header CSRF hiện có; refresh token không xuất hiện trong JSON Web. Native không có Origin/Sec-Fetch-Site được đi qua kiểm tra CSRF; request có dấu hiệu trình duyệt vẫn phải qua kiểm tra CSRF/Origin. Header Mobile không cấp role hay quyền. Không dùng header này như cách sửa lỗi CORS trên FE web.

### Xem trực tiếp giấy tờ minh chứng

`GET /api/v1/supporting-documents/{documentId}/preview`

Gửi Bearer của chủ tài liệu hoặc cán bộ được phép theo kiểm tra download hiện có. Trả200 stream PDF/PNG/JPEG với Content-Disposition inline; hỗ trợ range khi stream cho phép. FE dùng fetch có Bearer, tạo URL từ Blob để hiển thị; mở URL trực tiếp bằng tab thường không tự gửi Bearer. Response không cache. Sai quyền403, không có tài liệu404, dịch vụ lưu trữ không khả dụng503; DOC/DOCX trả415, hãy dùng API download. Preview không chuyển Word thành PDF và không mở truy cập công khai.

### Thủ tục nổi bật

`GET /api/v1/procedures/featured`

Public, không cần Bearer/body. Trả200 là mảng tối đa5 ProcedureSummaryDto, chỉ thủ tục active, mới tạo nhất trước. Đây là danh sách mới nhất, chưa phải thống kê lượt xem. Có thể trả mảng rỗng hoặc dưới5 mục. Không có metadata phân trang; muốn tìm kiếm/phân trang dùng GET /api/v1/procedures.

### Upload Word đã điền offline

`POST /api/v1/citizen/submissions/upload-filled-docx`

Công dân có quyền DocumentCitizen dùng khi đã tải và điền mẫu Word trên máy. Đây là alias của POST /api/v1/citizen/submissions/draft, cùng xử lý và kiểm tra. Gửi Bearer và multipart/form-data gồm `TemplateId`, `ApplicantId`, `ApplicationId`, `ChecklistId`, `File` (.docx). Hai ID hồ sơ/checklist vẫn bắt buộc để gắn đúng giấy tờ; không upload chỉ với ba trường đầu trong đề xuất FE. Để trình duyệt tự đặt boundary multipart.

Thành công201 trả DTO chứa `submissionId`, trạng thái và thông tin file. ApplicantId phải là người đăng nhập; hồ sơ phải thuộc người đó và đang DRAFT/NEED_REVISION; checklist phải thuộc hồ sơ và đúng template. Sai file/dữ liệu400, sai quyền403, thiếu dữ liệu liên quan404, trùng bản nháp hoặc trạng thái không phù hợp409. Dùng submissionId đã có để cập nhật thay vì tạo trùng. API này lưu bản điền, không tự submit hồ sơ hay xác nhận đủ giấy tờ.

## Chặng 3 P2 — AI/OCR cho công dân (21/10/2026)

Các API dưới đây nằm trong AIOCR, yêu cầu Bearer JWT IAM hợp lệ, không yêu cầu role quản trị riêng. **Từ 30/10/2026, riêng `POST /api/v1/ai/chat/completions` không cần đăng nhập (xem mục AI-GUEST-01).** Gateway có route giữ nguyên /api/v1/ai-ocr/... và /api/v1/ai/chat/... . Quyền đọc giấy tờ vẫn do DocumentForm/Workflow kiểm tra; đăng nhập không có nghĩa được đọc giấy tờ người khác.

### POST /api/v1/ai-ocr/cccd/extract

Dùng để điền gợi ý thông tin từ ảnh CCCD; người dùng phải xem lại trước khi lưu hồ sơ. Multipart/form-data: frontImage bắt buộc, backImage tùy chọn; PNG/JPEG, mỗi ảnh tối đa8MiB, tổng request tối đa17MiB. Không tự đặt boundary khi dùng FormData. Không lưu ảnh hoặc kết quả CCCD vào DB.

200 trả citizenId, fullName, dateOfBirth, gender, nationality, placeOfOrigin, placeOfResidence, dateOfExpiry, confidenceScore. Ngày YYYY-MM-DD; dữ liệu không đọc được/hạn không xác định có thể null. CCCD nếu có phải đủ12 chữ số. Confidence0..1 do AI tự đánh giá, không phải bằng chứng xác thực danh tính. Không dùng kết quả làm eKYC.

Thiếu ảnh/sai kích thước400, request quá lớn413, sai định dạng415, token thiếu/sai401; AI chưa bật/chưa có key/model/quota hết503; output sai/cắt502, timeout504. Chụp ảnh rõ đủ góc và thử lại; không tự thay dữ liệu null bằng thông tin đoán.

### POST /api/v1/ai/chat/completions

Dùng để hỏi cách chuẩn bị giấy tờ. Body:

```json
{ "message": "Tôi cần chuẩn bị gì để đăng ký tạm trú?", "conversationId": null, "wardCode": "WARD_001" }
```

Message bắt buộc, tối đa4000 ký tự; wardCode gồm chữ/số/gạch dưới/gạch ngang,1..50 ký tự. ConversationId null tạo phiên mới; các lượt tiếp dùng ID từ response và cùng wardCode. Phường là ngữ cảnh do user khai báo, chưa xác minh danh mục phường và không cấp quyền nghiệp vụ.

200 trả {conversationId,answer,relatedProcedures:[]}. Bản P2 này gọi Gemini thuần, CHƯA truy xuất catalog/pgvector và không cung cấp trích dẫn đã xác minh. Không xem câu trả lời là phí/thời hạn/quy định địa phương chính thức. FE hiển thị như văn bản, không render HTML không tin cậy. Không nhập mật khẩu, token hay số CCCD vào chat.

Chỉ chủ phiên được tiếp tục, ID khác chủ/không tồn tại404. Đổi wardCode trong phiên409: tạo phiên mới. Gửi đồng thời cùng phiên409 chat.busy: đợi lượt trước xong. Input sai400; database/migration/AI chưa sẵn sàng503; kết quả AI sai502; timeout504. User+Assistant lưu cùng transaction; nếu AI lỗi rollback cả lượt, không tạo câu trả lời giả. Không có idempotency key: timeout mạng sau commit có thể đã lưu; hãy đọc lịch sử trước gửi lại. Context gửi AI chỉ tối đa10 tin gần nhất và tin mới, không phải toàn bộ lịch sử.

### GET /api/v1/ai/chat/sessions

Lấy các phiên của chính người đăng nhập, mới nhất trước. Query pageNumber mặc định1 (1..100000), pageSize mặc định20 (1..50). 200 {items:[{id,wardCode,createdAt}],pageNumber,pageSize,totalCount}. Không có phiên trảitems rỗng. Sai phân trang400; token401; DB chưa sẵn sàng503.

### GET /api/v1/ai/chat/sessions/{sessionId}/messages

Lấy lịch sử một phiên của mình theo thời gian tăng dần, cùng query phân trang như trên. 200 {items:[{id,role,content,createdAt}],pageNumber,pageSize,totalCount}; role User hoặc Assistant. Phiên khác chủ/không tồn tại404; không thử ID người khác. Lịch sử lưu DB AIOCR, không đọc DB IAM. Hiện chưa có API xóa phiên hoặc chính sách tự xóa lịch sử.

### POST /api/v1/ai-ocr/documents/verify

Tiền kiểm giấy tờ đã upload, không upload lần hai:

```json
{ "applicationId": "GUID_HO_SO", "documentId": "GUID_GIAY_TO" }
```

Hai ID phải khác Guid.Empty; body<=4096byte. expectedType cũ vẫn được nhận (tối đa255 ký tự) nhưng bị bỏ qua, không dùng làm căn cứ AI. AIOCR chuyển Bearer sang API danh sách giấy tờ của hồ sơ trong DocumentForm, kiểm tra documentId nằm đúng applicationId rồi gọi download. Không dùng service key để bỏ qua quyền. Người gọi phải là chủ hoặc cán bộ được phân công theo DocumentForm; Manager không tự có quyền tải.

Hỗ trợ PDF/PNG/JPEG tối đa8MiB. 200 {isValid,documentTypeDetected,qualityIssues:[],confidence}. Kiểm tra mờ/lóa và loại giấy tờ là gợi ý từ AI; expectedType được lấy từ Title của mục checklist đã sao chép vào hồ sơ Workflow, thông qua ChecklistId của giấy tờ trong DocumentForm. Không lấy từ bản thủ tục hiện tại và không dùng loại do client truyền. Response thêm checklistId và expectedType để đối soát. Không xác nhận thật giả/tính pháp lý. Nếu có vấn đề, loại rỗng hoặc confidence<0.7 thì isValid bị hạ false. Không tự cập nhật checklist/trạng thái hồ sơ; cán bộ và công dân vẫn đối soát.

Sai IDs/body400; thiếu token401; bị DocumentForm từ chối403/404; file không thuộc hồ sơ404; file quá lớn413; DOC/DOCX/định dạng không hỗ trợ415 (chuyển sang PDF/ảnh); phụ thuộc không sẵn sàng503; AI trả sai502; timeout504. Lỗi trả ProblemDetails với code,traceId; lỗi model binding mặc định có errors. JWT401 và limiter429 có thể không có body ProblemDetails.

### Cấu hình và giới hạn P2

- Assistant__Enabled=true để bật các lời gọi Gemini mới; mặc địnhfalse. Không ảnh hưởng Extraction__Enabled/UseAI của thủ tục.
- Gemini__Key tham chiếu secret; Gemini__Model dùng model của dự án đã chọn. Không đổi billing hoặc tự chọn model khác. Các request gửi dữ liệu tài liệu tới Google Gemini; kiểm thử bằng tài liệu mẫu không chứa dữ liệu thật trước.
- Jwt__Key/Jwt__Issuer/Jwt__Audience phải khớp IAM. Luồng procedure-extractions nội bộ vẫn dùng X-Service-Key riêng.
  - Cập nhật 23/10/2026 (AIOCR-JWT-01): thiếu Jwt__Key hoặc khóa dưới 32 byte thì AIOCR dừng ngay khi khởi động với lỗi "Cần khóa Jwt:Key ít nhất 32 byte, giống IAM." — toàn bộ service (kể cả procedure-extractions) không chạy cho tới khi cấu hình đúng. Trước đây service vẫn chạy nhưng mọi request Bearer bị 401 `WWW-Authenticate: Bearer error="invalid_token"`.
  - Khi không đặt Jwt__Issuer/Jwt__Audience, AIOCR mặc định `wardmate`/`wardmate-client`, giống IAM và các service khác (trước đây mặc định sai `WardMate.IAM`/`WardMate.Client`). Nếu IAM trên môi trường của bạn cấp token với giá trị khác, phải đặt hai biến này cho AIOCR bằng đúng giá trị của IAM.
  - Cách khắc phục 401 `invalid_token` trên AIOCR: so sánh Jwt__Key/Jwt__Issuer/Jwt__Audience của container AIOCR với IAM (cùng secret khóa). Sau khi token hợp lệ, nếu nhận 503 `auth.session_unavailable` thì kiểm tra Iam__BaseUrl của AIOCR trỏ tới IAM thật, không phải localhost.
- ConnectionStrings__AiOcrDatabase: PostgreSQL riêng AIOCR; không dùng database/schema của service khác. Cần migration 20261021080951_ChatSessions trước dùng chat.
- Database__AutoMigrate mặc địnhfalse; chỉ bậttrue nếu muốn service tự apply migration lúc startup và đã cấu hình đúng database. Khi thiếu connection và bật migration, startup dừng.
- Services__DocumentForm__BaseUrl: URL cố định DocumentForm; dùng HTTPS trên Azure. Không có URL tùy ý trong request.
- Docker Compose profile ai (cập nhật 29/10/2026): chạy `docker compose --profile ai up -d --build` sẽ có thêm `aiocr-db` (PostgreSQL 16 riêng, cổng 127.0.0.1:5437, volume aiocr-data) và `ai-ocr`. Cần đặt `AIOCR_DB_PASSWORD` trong docker/.env. Mặc định AIOCR dùng aiocr-db và `AIOCR_AUTO_MIGRATE=true`; đặt `AIOCR_DATABASE_CONNECTION_STRING` để trỏ DB khác. Gateway đã trỏ cluster ai-ocr tới `http://ai-ocr:8080/` và phụ thuộc ai-ocr dạng không bắt buộc: không bật profile ai thì gateway vẫn chạy, chỉ route `/api/v1/ai/...` và `/api/v1/ai-ocr/...` lỗi. Chat/CCCD/verify còn cần `AIOCR_ASSISTANT_ENABLED=true`, `GEMINI_API_KEY`, `GEMINI_MODEL`; dùng JWT_KEY hiện có.
- Mỗi user tối đa10 request/phút cho nhóm endpoint mới (kể cả đọc lịch sử), vượt trả429. Bộ đếm ở từng replica, chưa là quota phân tán. HTTP Gemini timeout90giây; không tự retry để tránh nhân chi phí. Health hiện là liveness, Healthy không chứng minh DB/Gemini hoạt động.
- Gemini adapter dùng generateContent + inlineData + JSON Schema. Tham khảo hợp đồng: https://ai.google.dev/api/generate-content .

## Hạn kiểm tra/chuẩn bị giấy tờ — 21/10/2026

Đây là hạn hoàn tất tiền kiểm trên WardMate, KHÔNG phải hạn giải quyết hành chính hoặc AppointmentDate tại phường. Chính sách chủ dự án chốt:5ngày làm việc=45giờ, thứHai–thứSáu,07:30–16:30 Asia/Ho_Chi_Minh (UTC+07), tạm dừng khi chờ công dân bổ sung. Khung liên tục chưa trừ nghỉ trưa. Holidays hiệnrỗng do chưa cung cấp danh sách ngày nghỉ; không tự suy ra ngày lễ.

### Đọc deadline trong API hồ sơ

GET /api/v1/applications/{id}, GET /api/v1/officer/applications/{id} và response thao tác hồ sơ có thêm:

- firstSubmittedAtUtc: thời điểm nộp đầu, không đổi khi resubmit; dữ liệu cũ chưa có căn cứ để điền vẫnnull.
- dueAtUtc: hạnUTC do Workflow tính, có thể thay khi resume.
- documentsReadyAtUtc: aliasUTC của documentsReadyAt hiện có, không thêm mốc hoàn thành khác.
- deadlineStatus: KNOWN, UNKNOWN hoặc NOT_APPLICABLE. UNKNOWN không đồng nghĩa trễ hạn; NOT_APPLICABLE chỉ khi chính sách được cấu hình rõ Applicable=false lúc nộp đầu.
- deadlinePolicyCode/deadlinePolicyVersion, deadlineCalendarCode/deadlineCalendarVersion: mã/phiên bản đã áp dụng cho hồ sơ.
- deadlinePausedAtUtc: thời điểm bắt đầu pause đang mở, null nếu không pause.
- deadlineHistory: mảng {action,atUtc,actorId,dueBeforeUtc,dueAfterUtc}, action PAUSE/RESUME/CANCEL. Đây là auditdeadline riêng, không thay lịch sử trạng thái.

Các API danh sách công dân/cán bộ cũng trả firstSubmittedAtUtc,dueAtUtc,documentsReadyAtUtc,deadlineStatus,deadlinePausedAtUtc. FE không gửi dueAtUtc hay tự tính hạn để lưu. Quyền owner/cùng phường/Manager read-only giữ nguyên.

POST submit thành công khởi tạo firstSubmittedAtUtc và chụp toàn bộ chính sách/lịch ngày nghỉ vào DB. POST request-revision dừng đồng hồ; POST resubmit dùng lịch đã chụp để cộng giờ làm việc bị tạm dừng vào dueAtUtc. Không reset45giờ khi nộp lại. Hồ sơ trễ trước pause vẫn trễ, không được xóa phần trễ bằng yêu cầu bổ sung. Cancel đóng pause bằng sự kiện CANCEL, không chuyển sang hoàn thành.

Ví dụ nộp thứHai07:30 thì hạn thứSáu16:30; nộp ngoài giờ bắt đầu tính vào phiên làm việc tiếp theo. Backend lưuUTC, FE hiển thị giờViệtNam. Với lịch ngày nghỉ đã chốt cần tạo CalendarVersion mới trong cấu hình; hồ sơ cũ giữ snapshot, không tự áp dụng lịch mới.

### GET /api/v1/analytics/overview

Giữ Bearer và quyền Manager/phường hiện có, query From,To,ProcedureId như trước. Thêm deadlines:

- completedOnTime: đã sẵn sàng và documentsReadyAtUtc<=dueAtUtc.
- completedLate: đã sẵn sàng và documentsReadyAtUtc>dueAtUtc.
- completedMissingDeadline: đã sẵn sàng nhưng UNKNOWN, ghi riêng.
- completedNotApplicable: đã sẵn sàng nhưng NOT_APPLICABLE, ghi riêng.
- completedSampleCount: completedOnTime+completedLate. Chỉ số này là mẫu số của onTimeRate/lateRate, tỷ lệ0..100; không có mẫu trảnull.
- openOverdue: hồ sơ SUBMITTED/UNDER_REVIEW/NEED_REVISION còn mở và quá hạn, tách khỏi completedLate.
- openMissingDeadline, openNotApplicable, openPaused: số hồ sơ mở tương ứng.
- asOfUtc: thời điểm snapshotdeadline.

Hồ sơ hoàn thành lọc theo ngày documentsReadyAtUtc trong From–To (ngàyVN). Backlog mở là snapshot HIỆN TẠI của cùng phường/thủ tục, không giới hạn ngày nộp và không cộng dồn từng ngày; không dùng nó như backlog tại ngày To trong quá khứ. Pause trước hạn không bị tính quá hạn trong lúc chờ; pause sau hạn vẫn thuộc openOverdue. openPaused có thể giao với openOverdue.

TimelinessStatus=AVAILABLE nếu có mẫu hợp lệ; NO_KNOWN_COMPLETED_DEADLINES nếu không có. Metrics/totals cũ vẫn dùng cache theo Coverage; phầndeadline đọc trực tiếp Workflow nên có asOfUtc riêng và có thể mới hơn totals. Trends/procedures/officers cũng trả deadline và tỷ lệ; xem hướng dẫn bổ sung bên dưới. Nguồn Workflow mất kết nối/chưa deploy/khóa sai/nguồn quá lớn:overview trả lỗi, không giả lập0 hoặc tính UNKNOWN thành trễ. API nội bộ /internal/analytics/v1/deadlines dùng X-Analytics-Key, không dùng trực tiếp từ FE. Analytics cần Workflow:BaseUrl và Analytics:ServiceKey kể cả JobsEnabled=false.


### Bổ sung BE ngày 22/10/2026 — Đánh giá, tiền kiểm theo checklist và thống kê deadline

**POST /api/v1/citizen/feedback/{applicationId}**

Công dân có role REGISTERED_CITIZEN đánh giá hồ sơ của chính mình, kể cả sau khi cán bộ tiếp nhận tại quầy. Gửi Bearer và body `{"rating":5,"comment":"Hướng dẫn rõ ràng"}`. Hai trạng thái nhận đánh giá là DOCUMENTS_READY và OFFICIALLY_RECEIVED. Thành công201; mỗi hồ sơ chỉ có một đánh giá. Sai trạng thái409 feedback.not_ready: đợi giấy tờ sẵn sàng; đã đánh giá409 feedback.already_exists: gọi GET cùng đường dẫn để xem lại. Rating1–5, comment tối đa2000; không đổi quyền sở hữu hoặc cho phép sửa/xóa đánh giá. Hồ sơ người khác404, thiếu quyền403, token không hợp lệ401.

**POST /api/v1/ai-ocr/documents/verify**

Dùng kiểm tra sơ bộ ảnh/PDF đã tải lên đúng mục giấy tờ. FE chỉ gửi applicationId và documentId cùng Bearer. BE lấy ChecklistId từ DocumentForm, đọc checklist của hồ sơ từ Workflow và dùng Title làm loại giấy tờ cần đối chiếu. Giữ nguyên quyền tải của DocumentForm: chủ hoặc cán bộ được phân công; không dùng token đặc quyền. expectedType từ FE được bỏ qua kể cả khi khác checklist. Response200 giữ các trường cũ, thêm checklistId và expectedType thực tế.

Thiếu liên kết409 ai.checklist_required: tải giấy tờ lên đúng mục; mục không còn trong hồ sơ hoặc không có tên409 ai.checklist_mismatch: đối soát checklist. Sai hồ sơ/quyền401/403/404; Workflow chưa cấu hình503 ai.workflow_not_configured, dữ liệu nguồn sai503 ai.checklist_source_invalid. Cấu hình trên AIOCR thêm `Services__ApplicationWorkflow__BaseUrl` là địa chỉ Workflow; giữ `Services__DocumentForm__BaseUrl`. Docker Compose đã thêm URL nội bộ. Không thay model/key AI. AI chỉ tư vấn về loại và chất lượng, không chứng minh tính pháp lý, số bản, hay tự đánh dấu checklist hoàn tất.

**GET /api/v1/analytics/trends**, **GET /api/v1/analytics/procedures**, **GET /api/v1/analytics/officers**

Manager dùng Bearer, dữ liệu giới hạn phường của Manager do IAM xác minh. Giữ query From/To dạng yyyy-MM-dd (1–366ngày, không tương lai), ProcedureId tùy chọn; procedures/officers giữ Page/PageSize. Thành công200; mỗi item thêm deadlines với completedOnTime, completedLate, completedMissingDeadline, completedNotApplicable, completedSampleCount, openOverdue, openMissingDeadline, openNotApplicable, openPaused, asOfUtc, onTimeRate, lateRate.

- Trends: phân ngày hoàn tất theo UTC+07; deadlines của mỗi ngày chỉ chứa hồ sơ đã sẵn sàng. currentBacklog ở cấp response là hồ sơ đang mở tại asOfUtc, không phải lịch sử backlog ngày To; không cộng backlog vào từng ngày.
- Procedures: nhóm theo procedureId của hồ sơ; gồm cả nhóm có deadline nhưng cache metrics chưa có. Coverage vẫn phản ánh phần cache chưa cập nhật.
- Officers: nhóm theo assignedOfficerId lưu trên hồ sơ, không suy đoán người phụ trách cho dữ liệu cũ. unassignedDeadlines ở cấp response chứa hồ sơ chưa có cán bộ, không nằm trong totalCount cán bộ. Không dùng đây như bằng chứng trách nhiệm cá nhân hoặc thống kê lịch sử điều chuyển.
- Hoàn tất đúng hạn khi ready<=due; trễ khi ready>due. UNKNOWN/NOT_APPLICABLE tách riêng và loại khỏi mẫu số. Tỷ lệ0–100, null khi mẫu số0. OpenOverdue chỉ tính hồ sơ đang mở, giữ quy tắc pause hiện có; openPaused có thể giao với openOverdue nếu đã quá hạn trước khi dừng.
- Deadline đọc trực tiếp Workflow còn totals đọc cache Analytics: xem asOfUtc và Coverage riêng. Cả ba API nay cần Workflow:BaseUrl và Analytics:ServiceKey kể cả JobsEnabled=false. Nguồn thiếu procedureId trả503 analytics.deadline_dimensions_missing: deploy Workflow mới trước Analytics. Các lỗi nguồn khác giữ ProblemDetails, không giả0. Dữ liệu cũ vẫn UNKNOWN; không tạo deadline hồi tố.

Không có migration mới trong lượt này. Cần cập nhật image Workflow, AnalyticsSystem, AIOCR; FE nghiệm thu trên giao diện sau deploy.

## TASK-26 — Email trước, SMS sau (22/10/2026)

Email được tạo từ sự kiện Workflow qua RabbitMQ → inbox → notification_deliveries; không có API public gửi email tùy ý. IN_APP vẫn hoạt động độc lập. Nội dung HTML responsive và plain-text cùng được gửi, tên hiển thị “Hệ thống Một cửa WardMate”. Các trạng thái SUBMITTED/NEED_REVISION/DOCUMENTS_READY/OFFICIALLY_RECEIVED có hướng dẫn tương ứng, mã hồ sơ, thủ tục, tên công dân từ IAM, thời gian UTC+07. Yêu cầu bổ sung hiển thị Reason của lịch sử trạng thái; tiếp nhận tại quầy hiển thị ReceiptNumber/AppointmentDate. Thiếu thông tin hiển thị rõ “Chưa có thông tin”, không suy đoán. Các loại thông báo khác dùng nội dung chung.

### API nội bộ phục vụ email — không gọi từ FE

GET `/internal/notifications/v1/applications/{applicationId}/events/{eventId}/email-context` tại Workflow: gửi header X-Analytics-Key trùng Analytics:ServiceKey (tối thiểu32byte), không body. 200 trả applicantId, applicationCode, procedureTitle, status, notes, receiptNumber, appointmentDate, updatedAtUtc. Chỉ trả khi eventId là lịch sử trạng thái thuộc đúng applicationId; không có404, khóa sai/chưa cấu hình401. Cache-Control:no-store. Chỉ Analytics dùng API này, không đưa khóa lên FE. Notes lấy lịch sử của sự kiện, không phải ghi chú mới nhất; receipt/appointment chỉ trả cho OFFICIALLY_RECEIVED. Tên thủ tục, biên nhận, ngày hẹn là dữ liệu đang lưu trong hồ sơ tại lúc gửi, chưa có snapshot email riêng.

POST `/internal/v1/notification-recipients` tại IAM giữ body/quyền/khóa X-Notification-Service-Key hiện tại; DTO bổ sung fullName nullable từ hồ sơ người dùng. Không thay hợp đồng notification public/SignalR. Tên đọc từ IAM tại thời điểm gửi; không có profile sẽ hiển thị chưa có thông tin. Không đưa tên/ý kiến/email/số điện thoại thêm vào RabbitMQ event.

### Cấu hình và chạy local

Mẫu `appsettings.Development.json` của Analytics có Gmail smtp.gmail.com:587, Email.Enabled=true, From/Username đã cấu hình và Password rỗng. SMS mặc định false. Password phải lấy từ biến môi trường Email__Password; không điền vào file mẫu. Chạy ở root bằng PowerShell:

```powershell
./scripts/start-notifications-local.ps1
```

Script đọc docker/.env vào biến môi trường tiến trình rồi chạy Analytics localhost:5006; không tự chạy Docker, migration hoặc gửi email thử. Cần IAM localhost:5001, Workflow localhost:5003, PostgreSQL notifications localhost:5436 đã migration và RabbitMQ localhost:5672. Dừng container Analytics đang chiếm5006 trước khi chạy bản local. Có thể phát sinh email thật cho sự kiện đang chờ khi worker chạy.

Cấu hình cần có: NOTIFICATIONS_DB_PASSWORD, JWT_KEY, NOTIFICATIONS_ENABLED=true, NOTIFICATIONS_SERVICE_KEY (giống IAM), ANALYTICS_SERVICE_KEY (giống Workflow), RABBITMQ_USER/PASSWORD, NOTIFICATION_EMAIL_ENABLED=true, NOTIFICATION_EMAIL_HOST/PORT/FROM/USERNAME/PASSWORD. Script dùng issuer wardmate/audience wardmate-client theo Compose; nếu hệ thống của bạn dùng giá trị khác, chỉnh cho khớp IAM trước khi chạy. Không dùng app password Gmail như mật khẩu tài khoản thường.

Email:FrontendBaseUrl (Compose: NOTIFICATION_FRONTEND_URL) mặc định https://wardmate-frontend.vercel.app/. CTA ghép notification.ActionUrl với URL này, chỉ chấp nhận cùng origin HTTP(S), escape HTML tất cả nội dung. URL sai/khác origin: bỏ CTA và hướng dẫn đăng nhập, không gửi liên kết lạ.

SMTP bật TLS, timeout thực tế bằng cancellation15giây (thêm SmtpClient.Timeout=15000). Lỗi SMTP/timeout ghi mã notification.smtp_failed / notification.smtp_timeout, retry hiện có tối đa10lần rồi Dead; worker tiếp tục. Sent chỉ nghĩa SMTP chấp nhận, không bảo đảm vào inbox. Gmail không có idempotency: nếu đã nhận thư nhưng kết nối/commit DB lỗi, retry có thể gửi trùng. X-WardMate-Delivery-Id giúp đối soát, không tự chống trùng ở Gmail. Thiếu cấu hình/contact trả Blocked; hàng Blocked không tự chạy lại khi đổi cấu hình. Chưa có API requeue hoặc webhook bounce.

Ghi nhận lịch sử 22/10/2026 (đã được thay thế bởi tích hợp eSMS 23/10/2026 ở cuối tài liệu): SMS vẫn tắt. ISmsSender trả SmsDeliveryResult(Success,Status,ProviderMessageId,ErrorCode); adapter chưa có nhà cung cấp trả false/Blocked/null/sms.provider_not_configured, không gọi mạng. Chưa lưu ProviderMessageId vào DB hoặc nhận webhook trạng thái. Khi chọn Brandname sẽ bổ sung adapter, quy tắc retry và lưu mã nhà cung cấp; không báo đã hoàn tất gửi SMS thật.

Deploy code liên quan IAM và Workflow trước Analytics để có fullName và email-context; giữ hai service key đúng. Không migration mới. Không thay Gemini/billing.

## IAM — Email chào mừng và OTP đổi/đặt lại mật khẩu (22/10/2026)

**Đăng ký**: POST `/api/v1/auth/register` giữ body và response201 hiện tại. Tạo tài khoản và một bản ghi `iam.welcome_emails` trong cùng giao dịch; worker gửi HTML/plain-text chào mừng gồm FullName, Username, Email, hướng dẫn và CTA đăng nhập. SMTP lỗi không làm mất đăng ký; retry tối đa10 lần, không tạo trùng hàng theo UserId. SMTP không có bảo đảm exactly-once: trường hợp đã nhận thư nhưng commit DB lỗi có thể gửi trùng. Email này không xác minh quyền sở hữu email và không phải bước kích hoạt tài khoản.

### Yêu cầu OTP

POST `/api/v1/auth/password-otp/request`

Dùng khi quên mật khẩu hoặc muốn xác nhận bằng email. Browser gửi `X-CSRF-Protection: 1`, Origin đúng cấu hình như login; body JSON:

```json
{ "emailOrUsername": "ten_dang_nhap", "channel": "EMAIL", "purpose": "FORGOT_PASSWORD" }
```

Channel mặc định EMAIL, Purpose mặc định FORGOT_PASSWORD (không cần đăng nhập). Nếu purpose=CHANGE_PASSWORD, gửi thêm Bearer của chính tài khoản cần đổi; thiếu đăng nhập401. Purpose và channel phân biệt hoa thường. FE không nhận/gửi actorId; BE lấy từ JWT.

202 trả `{message: ...}` chung cho tài khoản hợp lệ, tài khoản không tồn tại/khóa/không đúng chủ, hoặc chưa đủ60giây. Không hiểu202 là SMTP đã giao thư vào inbox. Kiểm tra đúng email/tên đăng nhập và thư rác; đợi60giây rồi thử lại. Lỗi SMTP được ghi mã log chung và vô hiệu mã vừa tạo, vẫn trả202 để không lộ tài khoản. Cấu hình email bị tắt/thiếu503 iam.email_unavailable. SMS luôn400 iam.sms_unavailable “Kênh SMS đang được bảo trì, vui lòng chọn Email”. Dữ liệu sai400 validation_failed; CSRF/Origin sai403 iam.csrf_rejected.

Mỗi tài khoản (kể cả dùng cả email lẫn username, cả hai purpose) chỉ sinh mã mới sau60giây; mã mới vô hiệu mọi mã chưa dùng cũ. Mã ngẫu nhiên mật mã6chữ số,5phút tính từ lúc sinh. Thời gian SMTP có thể làm thời gian còn lại ngắn hơn5phút khi thư đến. Rate limit theo IP chung cho hai API:10request/phút/replica, vượt429 iam.otp_rate_limited + Retry-After60. Giới hạn tài khoản/attempt được thực thi trong DB; giới hạn IP không phải distributed limiter.

### Xác nhận OTP và đổi mật khẩu

POST `/api/v1/auth/password-otp/verify-and-change`

```json
{
  "emailOrUsername": "ten_dang_nhap",
  "otp": "839201",
  "newPassword": "ViDu-MatKhauMoi!2026",
  "confirmNewPassword": "ViDu-MatKhauMoi!2026",
  "purpose": "FORGOT_PASSWORD"
}
```

OTP là chuỗi6chữ số để giữ số0 đầu. Purpose phải trùng yêu cầu gửi; CHANGE_PASSWORD cần Bearer của chính chủ. Mật khẩu tối thiểu8ký tự, có hoa/thường/số/ký tự đặc biệt, tối đa72byte UTF-8 theo bcrypt; xác nhận phải khớp. Password không được gửi qua query string/log. Body haiAPI tối đa4096byte.

200 `{message: "Đổi mật khẩu thành công. Vui lòng đăng nhập lại."}`. Giao dịch khóa user bảo đảm một mã không dùng hai lần khi request đồng thời: cập nhật password_hash, đánh dấu mã IsUsed=true, vô hiệu các mã khác, thu hồi toàn bộ refresh token. Browser xóa refresh cookie; FE xóa access token trên client rồi về login. Access JWT đã cấp vẫn có thể dùng đến khi hết hạn tại các service; không tuyên bố bị vô hiệu ngay trên toàn hệ thống.

400 iam.otp_invalid dùng chung cho mã sai/hết hạn/đã dùng/tài khoản không khả dụng; sai mã tăng Attempts và hết5lần thì không nhận nữa. Yêu cầu mã mới sau cooldown. Sai định dạng/mật khẩu400 validation_failed; không tăng Attempts khi validation thất bại trước bước kiểm tra OTP. 429 đợi Retry-After. API đổi bằng mật khẩu hiện tại `/api/v1/users/me/change-password` vẫn giữ tương thích và nay cũng vô hiệu OTP cũ; không bắt buộc OTP cho API cũ trong lượt này.

### Cấu hình và migration

IAM appsettings có Email Host smtp.gmail.com, Port587, Username/From, DisplayName; Password rỗng và Enabled=false mặc định. Compose IAM ánh xạ NOTIFICATION_EMAIL_* từ docker/.env giống Analytics. Email:LoginUrl (IAM_EMAIL_LOGIN_URL) là CTA FE cấu hình được. Không đặt app password vào repo. Chạy không Docker cần đặt Email__Enabled=true và các Email__* trong môi trường process hoặc user-secrets; .NET không tự đọc docker/.env.

OTP lưu HMAC-SHA-256 (64hex) có salt Id/UserId/Purpose và khóa bí mật, không lưu OTP thô. PasswordOtp__HashKey tối thiểu32byte nếu cấu hình; nếu không có dùng Jwt:Key hiện có. Các replica phải cùng khóa; thay khóa làm mã đang chờ không dùng được. Đây là SHA-256 có khóa, tăng bảo vệ so với hash trần6số. OTP không nằm trong welcome queue, không tự retry gửiOTP vì không lưu mã thô; người dùng yêu cầu lại. Chưa có job dọn OTP hết hạn hoặc màn hình requeue welcome hết retry.

Áp dụng migration AddUserOtpsTable trên database IAM trước khi deploy code mới (kể cả Email tắt, đăng ký vẫn ghi hàng đợi). Tạo schema iam với user_otps và welcome_emails; FK tới users hiện tại ở public. SQL idempotent và hướng dẫn baseline xem PROGRESS.md. Không chạy script ở DB Workflow/DocumentForm. Chưa áp dụng SQL lên cloud trong lượt này.

### SQL Supabase cho IAM OTP

File: `docs/sql/iam-add-user-otps.sql`. Chỉ chạy trong database IAM, yêu cầu lịch sử đã có `20261021100000_CounterReceiptPermissions`. Script EF idempotent có preflight và transaction; nếu thiếu baseline sẽ dừng, không tự sửa lịch sử migration. Nếu đã có migration đích, script không tạo lại bảng.

1. Chọn đúng dự án Supabase IAM → SQL Editor.
2. Mở file SQL trên, sao chép toàn bộ và Run.
3. Xác nhận bằng truy vấn:

```sql
SELECT migration_id, product_version
FROM public."__EFMigrationsHistory"
WHERE migration_id = '20261022063951_AddUserOtpsTable';
SELECT to_regclass('iam.user_otps'), to_regclass('iam.welcome_emails');
```

4. Deploy IAM mới với Email__Enabled=true, cấu hình SMTP và Jwt__Key hợp lệ. Đăng ký mới sẽ tạo welcome queue; tài khoản cũ không được gửi chào mừng hồi tố.

Nếu preflight báo thiếu baseline: cập nhật các migration IAM trước đó rồi chạy lại, không INSERT thủ công vào __EFMigrationsHistory. Mất kết nối hoặc lỗi transaction: kiểm tra trạng thái rồi chạy lại script; không tự tạo bảng riêng ngoài migration.


### Cập nhật IAM từ baseline cũ (22/10/2026)

Nếu SQL OTP báo thiếu baseline CounterReceiptPermissions và migration IAM mới nhất là `20261016154952_WorkflowReadinessPermission`, dùng toàn bộ `docs/sql/iam-catchup-readiness-to-otp.sql` trong SQL Editor của database mà IAM đang kết nối. Script áp dụng lần lượt ManagerWorkflowReadScope, CounterReceiptPermissions, AddUserOtpsTable; bỏ qua migration đã ghi nhận. Không cần chạy lại script OTP riêng sau đó.

Script cấp MANAGER quyền đọc Workflow và bỏ bốn quyền xử lý (assign/comments/revision/readiness); cấp quyền tiếp nhận cho FRONT_DESK_OFFICER và quyền hủy cho role đã có workflow.submit; cuối cùng tạo iam.user_otps và iam.welcome_emails. Giữ nguyên lịch sử Procedure nếu database đang dùng chung. Không xóa preflight hay chèn migration history thủ công. Mỗi migration có transaction riêng; nếu bước sau lỗi, bước trước có thể đã commit. Sửa nguyên nhân rồi chạy lại script. Không chạy đồng thời với auto-migrate của ứng dụng.

Xác nhận đủ ba migration mới trong public."__EFMigrationsHistory" và hai bảng iam.user_otps, iam.welcome_emails trước khi thử API OTP. Đây là cập nhật schema/quyền, không đổi hợp đồng API.


### IAM — OTP qua eSMS (22/10/2026)

> ⚠️ **Đã gỡ ngày 29/10/2026 (SMS-REMOVE-01).** Mục này chỉ còn giá trị lịch sử; xem mục SMS-REMOVE-01 ở cuối tài liệu.

Dùng POST /api/v1/auth/password-otp/request với body {"emailOrUsername":"ten-dang-nhap","channel":"SMS","purpose":"FORGOT_PASSWORD"}. API dùng số di động đã lưu trong UserProfile, không nhận số tùy ý từ client. CHANGE_PASSWORD cần Bearer của chính tài khoản. Browser tiếp tục cần Origin được phép và X-CSRF-Protection: 1; giới hạn 10 request/IP/phút hiện hữu không đổi.

202 trả message chứa số đã che khi eSMS chấp nhận yêu cầu gửi thật. CodeResult=100 là nhà cung cấp chấp nhận, không phải xác nhận điện thoại đã nhận. Sandbox=1 trả message thử nghiệm không gửi SMS. Tài khoản không khả dụng hoặc đang cooldown vẫn trả 202 chung. Thiếu số:400 iam.phone_not_configured; sai định dạng:400 iam.phone_invalid; tắt/thiếu cấu hình:400 iam.sms_unavailable; eSMS lỗi/timeout:503 iam.sms_delivery_failed. Cập nhật số hoặc chọn EMAIL; đợi tối thiểu60s khi gửi lại. Không tự retry SMS để tránh gửi trùng/tính phí trùng.

Xác nhận bằng POST /api/v1/auth/password-otp/verify-and-change với {"emailOrUsername":"ten-dang-nhap","otp":"123456","newPassword":"<mật khẩu mới>","confirmNewPassword":"<mật khẩu mới>","purpose":"FORGOT_PASSWORD"}. Không cần channel; lấy challenge mới nhất theo purpose dù EMAIL hay SMS. Thành công200, sai/hết hạn400 iam.otp_invalid; dùng một lần,5phút,5lần thử. Thành công thu hồi refresh token; JWT access hiện hữu vẫn có thể sống đến hết hạn. FE xóa token và yêu cầu đăng nhập lại.

Cấu hình IAM: Sms__Enabled=true, Sms__Provider=eSMS, Sms__ApiKey/Sms__SecretKey từ secret môi trường, Sms__Brandname=Baotrixemay, Sms__SmsType=2. Sms__Sandbox=1 chỉ kiểm tra tích hợp; =0 gửi thật có thể tính phí. Compose đọc đúng các tên Sms__* từ docker/.env; appsettings và .env.example không chứa khóa, mặc định tắt và Sandbox1. Nội dung mẫu: {CODE} la ma xac minh dang ky Baotrixemay cua ban. Brandname khác được thay vào cùng mẫu nhưng phải đăng ký/duyệt mẫu tương ứng với eSMS. Không thay cấu hình SMS của AnalyticsSystem. Không cần migration mới vì user_otps đã hỗ trợ SMS.

Tài liệu nhà cung cấp: https://developers.esms.vn/esms-api/ham-gui-tin/tin-nhan-sms-otp-cskh và https://developers.esms.vn/en/esms-api/moi-truong-test-sandbox .


### Bảo mật tài khoản — xác minh số, hạn mức OTP, thu hồi phiên (23/10/2026)

> ⚠️ **Đã gỡ ngày 29/10/2026 (SMS-REMOVE-01).** Mục này chỉ còn giá trị lịch sử; xem mục SMS-REMOVE-01 ở cuối tài liệu.

**Xác minh số điện thoại (chính chủ, Bearer bắt buộc):**
- GET /api/v1/users/me/phone-verification trả200 {verified,maskedPhoneNumber}. Chỉ dùng cho tài khoản đang đăng nhập; số cũ chưa tự được công nhận là đã xác minh.
- POST /api/v1/users/me/phone-verification/request: {"phoneNumber":"0987654321","currentPassword":"<mật khẩu hiện tại>"}. Trả202 message khi eSMS chấp nhận; nhận số mới chỉ trong challenge, chưa thay profile. Cần profile cá nhân và SMS thật (Enabled, Sandbox0).400 iam.phone_invalid/iam.sms_unavailable/iam.otp_limit;401 mật khẩu sai/phiên không hợp lệ;503 nhà mạng lỗi. Giới hạn body4KiB và rate limiter OTP chung10request/IP/phút. Không nhập số của người khác.
- POST /api/v1/users/me/phone-verification/confirm: {"otp":"123456"}.200 message khi khớp mã trong5phút, tối đa5lần thử. Sau đó cập nhật phone profile và dấu xác minh;400 iam.otp_invalid hoặc iam.profile_required. Khi nhập sai mã đã đúng định dạng, Attempts tăng. Request mới vô hiệu OTP trước đó. Thay phone qua API profile thông thường xóa dấu xác minh; cần thực hiện luồng này lại.

**Khôi phục mật khẩu:** POST /api/v1/auth/password-otp/request giữ body hiện có nhưng202 luôn là message chung: không trả masked phone hoặc lỗi thiếu phone theo tài khoản nữa. SMS chỉ gửi nếu số profile khớp số đã xác minh. Người chưa xác minh dùng Email để khôi phục, đăng nhập rồi xác minh số. Không dựa vào202 để khẳng định tin đã đến; provider lỗi cũng trả202 chung và expire mã. Lỗi cấu hình kênh vẫn400/503, limiterIP429. Verify-and-change giữ hợp đồng cũ. Giới hạn mặc định rolling24h:10 yêu cầu/tài khoản, trong đó5SMS (bao gồm xác minh phone, lần gửi lỗi đã ghi nhận); cooldown60s xuyên kênh. Có thể chỉnh PasswordOtp__MaxRequestsPer24Hours (1..100), PasswordOtp__MaxSmsPer24Hours (1..20). Đây không phải ngân sách toàn hệ thống.

**Thu hồi phiên:** JWT IAM mới có security_stamp. Khi đổi mật khẩu bằng mật khẩu cũ hoặc OTP, BE đổi stamp và revoke mọi refresh token cùng transaction. IAM từ chối access token có stamp cũ/thiếu stamp. Các service AIOCR, ProcedureCatalog, DocumentForm, Workflow, Analytics kiểm tra IAM qua Iam__BaseUrl sau authentication, không cache;401 auth.session_revoked khi phiên bị từ chối,503 auth.session_unavailable khi IAM không xác minh được. FE nhận401 thì xóa phiên/đăng nhập lại;503 thì báo tạm gián đoạn, không xóa phiên ngay. Request đã vào xử lý trước lúc đổi mật khẩu không bị hủy hồi tố. SignalR hiện kiểm tra trước gửi/gọi hub và định kỳ (mặc định15s), không khẳng định socket đóng ngay tức thì.

**Triển khai:** áp dụng docs/sql/iam-account-security-hardening.sql vào đúng DB IAM đã có AddUserOtpsTable; sau đó deploy IAM và cả5service tiêu thụ token. Cấu hình Iam__BaseUrl tới IAM thực trên Azure, không dùng localhost. Compose đã map; chạy trực tiếp có localhost5001 cho AIOCR/Procedure/Document. Không còn chấp nhận JWT thiếu stamp: client đăng nhập lại hoặc refresh nếu refresh còn hợp lệ. Không chạy SQL đồng thời auto-migrate. Chưa áp dụng SQL cloud trong lượt triển khai code.

**Dọn dữ liệu:** worker IAM chạy mỗi giờ, mỗi loại tối đa1000 hàng/lượt; xóa OTP hết hạn, refresh token hết hạn và welcome mail gửi thành công quá30ngày. AccountSecurity__RetentionDays clamp2..365; giữ tối thiểu2ngày để không mất cửa sổ hạn mức24h. Email đang chờ/thất bại giữ lại để điều tra; chưa có màn quản trị gửi lại.

Khi sửa số qua profile hoặc xóa profile, các mã OTP SMS đang hiệu lực cũng bị hủy. FE phải yêu cầu mã mới sau khi hoàn tất xác minh số.


### TASK-25/27 — Chốt hợp đồng thông báo Workflow (23/10/2026)

Luồng BE: lưu trạng thái/nhận xét và workflow_outbox cùng SaveChanges -> publisher persistent RabbitMQ có confirms/mandatory -> queue wardmate.notifications.workflow.v1 -> notification_inbox theo EventId (ACK chỉ sau insert) -> transaction tạo notifications và notification_deliveries -> worker phát tín hiệu PostgreSQL -> listener mỗi replica Analytics -> kiểm tra IAM -> SignalR ReceiveNotification/UpdateUnreadCount.

Người nhận: công dân chủ hồ sơ nhận thay đổi trạng thái/nhận xét; hồ sơ SUBMITTED chưa phân công báo cán bộ cùngphường có workflow.queue.read; SUBMITTED/UNDER_REVIEW đã phân công chỉ cán bộ đó nếu còn đúngphường/quyền. Không gửi nội dung biểu mẫu/nhận xét hay token qua RabbitMQ; notification chỉ hướng dẫn mởhồsơ. Tài khoản khóa/đổi phường bị kiểm tra lại trước gửi; người dùng offline vẫn có thông báo trong DB.

SignalR /hubs/notifications giữ nguyên JWT và contract: GetNotifications(page=1,pageSize=20) (1..100), GetUnreadCount(), MarkRead(notificationId). FE gọi GetNotifications/GetUnreadCount sau mỗi kết nối/reconnect và khi quay lại tab; deduplicate ReceiveNotification theo id vì transport có thể giao lại. MarkRead chỉ chínhchủ/đúngphường; cập nhật bộđếm tới replica khác bằngNOTIFY. Không có HTTP REST notifications mới trong lượt này.

Triển khai: bật RabbitMq__Enabled trên Workflow/Analytics, Notifications__WorkersEnabled trên Analytics; cùng host/vhost/user/password/TLS RabbitMQ. IAM/Analytics dùng cùng Notifications__ServiceKey đủ32ký tự. Analytics Iam__BaseUrl đúng; migrations outbox/inbox/deliveries hiện hữu đã áp dụng. Giữ ít nhất1replica Workflow và Analytics khi cần worker xử lý liên tục; HTTP scale-to-zero không tự thức dậy chỉ vì có hàng trong DB. RabbitMQ cần volume bền và quyền giới hạn vhost.

Realtime nhiều replica: NotificationsDatabase phải cùngdatabase giữa các replica; LISTEN cần kết nối direct hoặc session-pooling, không dùng transaction-pooling. Nếu connection DB chính dùng transaction pool, thêm ConnectionStrings__NotificationRealtimeDatabase trỏ trực tiếp/session tới cùngDB. Listener tắt multiplexing, keepalive30s; không có Redis dependency. SignalR vẫn cần sticky session khi dùng negotiate và nhiều replica (hoặc WebSocket skipNegotiation phù hợp). NOTIFY chỉ có UUID, phát sau commit, không bền khi listener offline; client tải lại DB qua hub sau reconnect/refresh. Sent của IN_APP nghĩa tín hiệu đã commit, không phải UI đã nhận/đãđọc.

Vận hành: Outbox retry không giới hạn với backoff tối đa300s; Inbox/Delivery tối đa10lần rồiDead. Event sai contract vào Rabbit dead queue; Blocked là kênh chưacấuhình, Suppressed là người nhận khôngcònphùhợp. SQL kiểmtra dưới đây chạy ở DB tươngứng, không trộn database service:

Workflow:
```sql
SELECT count(*) AS pending, min(created_at) AS oldest_pending
FROM workflow_outbox WHERE published_at IS NULL;
SELECT id, attempts, next_attempt_at, last_error
FROM workflow_outbox WHERE published_at IS NULL ORDER BY created_at LIMIT 50;
```
Analytics:
```sql
SELECT "State", count(*) FROM notification_inbox GROUP BY "State";
SELECT "Channel", "State", count(*) FROM notification_deliveries GROUP BY "Channel", "State";
SELECT "Id", "Attempts", "ErrorCode" FROM notification_inbox WHERE "State"='Dead' LIMIT 50;
SELECT "Id", "NotificationId", "Channel", "ErrorCode" FROM notification_deliveries WHERE "State" IN ('Dead','Blocked') LIMIT 50;
```
Sau khi sửa nguyên nhân, operator có thể replay đúng một InboxDead hoặc DeliveryDead/Blocked: cập nhật State=Pending,Attempts=0,NextAttemptAt=now(),ErrorCode=NULL theo Id và điều kiệnstate. Không xóa notification/inbox, không đổi EventId, không replay Sent tựđộng (Email cóthểgửitrùng). Dead queue Rabbit phải kiểmtra/sửa producer và replay cóchọnlọc giữ EventId, không đẩy lại toàn bộ vôhạn. Hiện chưa có API quản trịreplay; thao tácDB/broker dooperator cóquyền. Email/SMS làTASK26; SMS Analytics đã tích hợp eSMS ngày 23/10/2026; xem runbook notification-sms-operations.md, khác SMS OTP IAM.

### Chẩn đoán lỗi xác minh phiên IAM — cập nhật 23/10/2026
Áp dụng cho API được bảo vệ bởi AccountSessionMiddleware, gồm DocumentForm. Response 401 auth.session_revoked hoặc 503 auth.session_unavailable bổ sung traceId để đối chiếu log; không thay đổi request hoặc quyền truy cập. FE gặp 503 giữ phiên và thông báo thử lại, gửi traceId cho vận hành.
Log "IAM session check failed" phân biệt invalid_base_url, upstream_response (kèm HTTP status), transport_* (loại lỗi mạng .NET), timeout và invalid_authorization_header. Chỉ log authority IAM và traceId; không log token, body, query hoặc exception message. Nếu target là localhost trên Azure, kiểm tra cấu hình runtime Iam__BaseUrl; nếu upstream 5xx, kiểm tra IAM cùng thời điểm. Không suy ra lỗi role hoặc applicationId từ 503.

### TASK-23 — Tra cứu QR chuyển hướng trực tiếp PDF & Tự động gộp đơn trọn bộ (23/10/2026)

- **Method & Tuyến đường:** `GET /api/v1/public/applications/{applicationId}/pdf-redirect`
  - **Service:** DocumentForm (Public API, `[AllowAnonymous]`)
  - **Mục đích & Cách sử dụng:** Khi công dân hoặc cán bộ quét mã QR in trên giấy tờ, trình duyệt hoặc thiết bị quét tự động nhận mã HTTP 302 chuyển hướng thẳng đến SAS URL của file PDF lưu trên Azure Blob Storage (thời hạn 15 phút, không cần đăng nhập).
  - **Cơ chế gộp tự động đa đơn (Multi-submission PDF Merge):**
    - Nếu hồ sơ chỉ có đúng 1 đơn: Chuyển hướng thẳng đến file PDF của đơn đó.
    - Nếu hồ sơ có nhiều đơn (2, 3, 5, 10 đơn...): Hệ thống tự động gom các đơn, lọc lấy bản PDF mới nhất của từng đơn (nhóm theo `SubmissionId`), nạp sang Gotenberg `/forms/pdfengines/merge` để nối thành 1 file PDF trọn bộ `combined_application_{guid}.pdf` và chuyển hướng đến file này.
    - Cache: File gộp được tái sử dụng nếu thời gian tạo lớn hơn thời gian của tất cả các đơn thành phần. Khi bất kỳ đơn nào được bấm xuất lại PDF (có bản PDF mới hơn), hệ thống sẽ tự động ghép lại bản mới nhất.
  - **Loại bỏ mã QR trong nội dung tờ đơn:** Quá trình xuất PDF không dán hình ảnh mã QR vào trang cuối biểu mẫu, giữ trang in văn bản của người dân sạch sẽ, chuẩn thể thức văn bản hành chính.
  - **Lưu ý mã lỗi:**
    - `404 qr.not_found`: Hồ sơ chưa có mã QR tra cứu hoặc chưa xuất giấy tờ.
    - `404 qr.pdf_not_found`: Hồ sơ chưa có file PDF nào được tạo.
    - `404 qr.pdf_blob_missing`: File PDF không tìm thấy trên hệ thống Azure Blob Storage.


### Analytics Azure migration và worker — 23/10/2026
Đã áp dụng migration AnalyticsMetricsAndCitizenFeedback vào database cấu hình của Analytics (fallback NotificationsDatabase), tạo schema analytics riêng. Không dùng Database__AutoMigrate để chạy migration các context không liên quan. Analytics__JobsEnabled=true, LookbackDays=7, Cron=15 1 * * *, timezone Asia/Ho_Chi_Minh; worker đã có heartbeat. Dữ liệu metrics chưa có trước lượt tổng hợp đầu tiên: FE hiển thị coverage/missingDates; IT_ADMIN có thể gọi POST /api/v1/analytics/jobs/rebuild với {"from":"2026-10-17","to":"2026-10-23"}, sau đó GET /api/v1/analytics/jobs/{jobId}. Không coi bảng rỗng là đầy đủ dữ liệu. Chưa kiểm tra lại endpoint với JWT người dùng thật sau sửa.

## IAM — Khởi tạo Manager và Procedure Manager (Option A, 23/10/2026)

Hai API dành cho IT_ADMIN đang hoạt động, có quyền RBAC quản trị hiện hữu và `iam.accounts.manage`. Dùng để tạo tài khoản công vụ trực tiếp, không đăng ký công dân trước rồi nâng role. Bearer token và JSON; không nhận role từ client.

### POST /api/v1/accounts/manager

Tạo lãnh đạo gắn phường. Ví dụ body (dữ liệu minh họa):

```json
{"username":"manager_demo","email":"manager@example.com","password":"Example@123","fullName":"Lãnh đạo minh họa","wardId":"11111111-1111-1111-1111-111111111111"}
```

Lấy wardId thật từ `GET /api/v1/accounts/wards`, không dùng GUID minh họa. wardId thiếu/null trả400 `iam.ward_required`; GUID đúng định dạng nhưng không tồn tại (kể cả Guid.Empty) trả404 `iam.ward_not_found`; GUID sai định dạng trả lỗi binding400.

### POST /api/v1/accounts/procedure-manager

Tạo người quản lý danh mục thủ tục. Body cùng các trường như trên; wardId có thể null hoặc bỏ qua. Nếu truyền thì phải tồn tại. Role cố định PROCEDURE_MANAGER, không tự giới hạn quyền Catalog theo wardId.

```json
{"username":"procedure_demo","email":"procedure@example.com","password":"Example@123","fullName":"Cán bộ danh mục minh họa","wardId":null}
```

### Kết quả và cách xử lý lỗi cho cả hai API

- 201 Created: Location `/api/v1/accounts/{id}`; body ManagedUserDto gồm id,username,email,isActive,wardId,wardName,profile,roles. Chỉ có role MANAGER hoặc PROCEDURE_MANAGER tương ứng; profile có fullName; không trả password/hash. ID role lấy từ DB, không hard-code số trong FE. JSON hiện bỏ thuộc tính null: wardId/wardName/các field profile trống có thể không xuất hiện.
- Username <=100 ký tự theo mẫu chữ không dấu/số/_.-; email hợp lệ <=255; fullName bắt buộc <=255. Username/email lưu trim và lowercase, fullName trim.
- Password >=8 ký tự, có hoa/thường/số/ký tự đặc biệt, <=72 byte UTF-8. Không dùng mật khẩu mẫu trong vận hành.
- 400 `validation_failed`: sửa trường theo lỗi; body null hoặc JSON/GUID sai có thể do model binding trả400 theo pipeline ASP.NET hiện tại.
- 401: thiếu/token không hợp lệ, đăng nhập lại. 403 `iam.forbidden` theo policy/handler: tài khoản không đủ vai trò/quyền, không xử lý bằng cách thử lại token của công dân.
- 404 `iam.ward_not_found`: tải lại danh sách phường. 404 `iam.role_not_found`: role hệ thống bị thiếu, nhờ IT Admin khôi phục cấu hình role trước khi thử lại.
- 409 `iam.duplicate_account`: username/email đã có, kể cả tạo đồng thời; đổi thông tin hoặc kiểm tra tài khoản vừa tạo trước khi retry.
- User/profile/role/audit lưu chung transaction dưới khóa RBAC. Audit action `account.manager_created` / `account.procedure_manager_created`, details chỉ wardId; không ghi mật khẩu.
- API này không gửi email welcome/OTP, không tạo token đăng nhập, không thêm cơ chế buộc đổi mật khẩu lần đầu. Người dùng đăng nhập bằng luồng IAM hiện có.
- Giữ nguyên API RBAC nâng cao và quyền tạo front-desk của IT_ADMIN/Manager hiện tại. “Một role” chỉ bảo đảm tại thời điểm tạo qua hai API này, không cấm quản trị RBAC gán thêm role sau đó.
- Không cần migration/cấu hình mới. Cần deploy IAM mới để Swagger/routes xuất hiện; build local không chứng minh đã deploy.
## TASK-26 — SMS thông báo hồ sơ qua eSMS (23/10/2026)

> ⚠️ **Đã gỡ ngày 29/10/2026 (SMS-REMOVE-01).** Mục này chỉ còn giá trị lịch sử; xem mục SMS-REMOVE-01 ở cuối tài liệu.

Đã thay stub SMS Analytics bằng adapter eSMS; phần SMS OTP IAM không thay đổi. Workflow phát sự kiện qua TASK-27, inbox tạo delivery SMS khi `Sms:Enabled=true`, worker lấy liên hệ hiện tại từ IAM và gửi nền. FE không gọi API gửi SMS trực tiếp; routes, body, response HTTP, DTO và token của API hồ sơ/thông báo giữ nguyên. Việc gửi thất bại không đổi kết quả tạo/nộp hồ sơ. Không dùng trạng thái hồ sơ hoặc HTTP 200 để kết luận SMS đã đến điện thoại.

(Lịch sử — runbook SMS đã gỡ ngày 09/11/2026.) Mẫu cấu hình mặc định tắt, Sandbox=1, secret và template để trống. Mẫu CSKH cần được nhà mạng duyệt; không tái sử dụng mẫu OTP. Missing template/phone/config trả trạng thái delivery Blocked, không phải ProblemDetails của API hồ sơ. Timeout/kết quả không rõ là Unknown; crash có thể giữ Dispatching; operator phải đối soát trước khi gửi lại. Không áp dụng hướng dẫn replay tổng quát cho Unknown/Dispatching.

Migration `20261023150528_EsmsNotificationDelivery` thêm `external_message_id`, `provider`, `is_sandbox` vào `notification_deliveries`. SQL idempotent: [notification-esms-delivery.sql](sql/notification-esms-delivery.sql), dành cho database Analytics có baseline ReliableNotificationDelivery. Không có endpoint webhook xác nhận SMS đến điện thoại trong phạm vi hiện tại. Không gọi SMS thật hoặc sandbox trong lượt phát triển này.

## Phân công hồ sơ theo lĩnh vực — 24/10/2026

Lĩnh vực là **ưu tiên mềm**: cán bộ vẫn xem/nhận được hồ sơ lĩnh vực khác trong cùng phường. Cán bộ không có assignedCategories phụ trách mọi lĩnh vực. Manager được giao/chuyển người phụ trách qua quyền mới `workflow.assign.manage`; không được comment, yêu cầu bổ sung, xác nhận sẵn sàng hoặc tiếp nhận tại quầy thay cán bộ.

### Dữ liệu FE cần đọc

- GET `/api/v1/users/me` và `/api/v1/users/access-context`: thêm `assignedCategories: [3,7]`. Access-context còn trả `fullName`; Workflow lấy lại ngữ cảnh từ IAM mỗi request, không tin field FE tự gửi.
- Summary của danh sách công dân/cán bộ và ApplicationDto chi tiết có `categoryId`, `categoryName`, `assignedOfficerName`, `assignedAt`, `resubmitCount`, `assignmentVersion`. Các snapshot mới nullable, version bắt đầu 0. Chi tiết thêm `assignmentHistory` (action, fromOfficerId, toOfficerId, actorId, reason, createdAt).
- Snapshot lĩnh vực lấy từ Catalog khi tạo; đổi thủ tục không đổi hồ sơ cũ. Hồ sơ cũ giữ NULL và FE hiển thị “Chưa xác định lĩnh vực”. Không chạy backfill từ Catalog hiện tại vì không chứng minh lĩnh vực lịch sử. Tên cán bộ là snapshot lúc nhận/giao/chuyển, có thể NULL nếu IAM chưa có profile.

### GET `/api/v1/officer/applications` và `/pending`

Giữ quyền đọc, phạm vi phường và loại hồ sơ do chính người gọi nộp. Danh sách tổng hợp giữ các bộ lọc cũ, thêm:

| Query | Cách dùng |
|---|---|
| categoryIds=3,7 | ID dương, tối đa100 phần tử; lọc snapshot |
| scope=my-categories | Lọc lĩnh vực được giao; danh sách lĩnh vực rỗng không lọc; Manager bỏ qua scope này |
| assignee=me hoặc unassigned | Hồ sơ của mình hoặc chưa phân công |
| assignee={GUID} | Chỉ Manager được lọc theo cán bộ cụ thể |
| overdue=true | Deadline KNOWN, có dueAtUtc, chưa sẵn sàng, đang SUBMITTED/UNDER_REVIEW/NEED_REVISION, và dueAtUtc trước thời điểm bắt đầu pause (nếu đang pause) hoặc trước UTC hiện tại (nếu không pause). Hồ sơ đã quá hạn rồi mới chuyển sang chờ bổ sung vẫn là quá hạn, giống `openOverdue` của Analytics |
| sort=submittedAt hoặc -submittedAt hoặc dueAt | Sắp xếp rõ ràng; giá trị NULL xếp cuối |

Không truyền sort: cán bộ thấy lĩnh vực mình trước, rồi UpdatedAt giảm dần (pending dùng SubmittedAt tăng dần), Id làm khóa phụ. Đây là ưu tiên, không ẩn lĩnh vực khác. Manager giữ thứ tự thời gian, không ưu tiên lĩnh vực. `/pending` vẫn giữ phạm vi trạng thái và người phụ trách hiện hữu; dùng danh sách tổng hợp để xem toàn phường. Trả200 ApplicationPage; bộ lọc mới sai trả400 `workflow.validation`, sửa query rồi gọi lại. Deadline UNKNOWN/NOT_APPLICABLE hoặc đã hoàn thành không được gộp vào đang quá hạn. Hồ sơ đang pause chỉ tính quá hạn nếu đã quá hạn trước lúc pause.

### Cán bộ tự nhận / trả lại

- POST `/api/v1/officer/applications/{id}/assign` giữ request không body và policy `workflow.assign`. Nhận khác lĩnh vực vẫn được. Nay ghi snapshot tên, thời điểm, tăng assignmentVersion và lịch sử CLAIM. Người phụ trách được giữ qua lần nộp lại.
- POST `/api/v1/officer/applications/{id}/release`, Bearer cán bộ đang thụ lý, policy `workflow.assign`, body `{"reason":"Chuyển cán bộ phụ trách đất đai","expectedAssignmentVersion":1}`. Version tùy chọn, nên gửi để phát hiện dữ liệu cũ. Lý do trim 5–500 ký tự. Chỉ UNDER_REVIEW: về SUBMITTED, xóa người/tên/thời điểm phân công; giữ nhận xét, snapshot, deadline. Ghi RELEASE. Trả200 ReviewResultDto;400 `workflow.validation`,403 `workflow.not_assignee`,404 ngoài phạm vi,409 `workflow.invalid_status` hoặc `workflow.assignment_conflict`. Gặp409 tải lại; không tự retry với version mới.
  - **Từ 10/11/2026 (WF-ASSIGN-REL-01):** cũng gọi được khi hồ sơ **NEED_REVISION** (cán bộ bận, muốn gỡ mình khỏi hồ sơ đang chờ người dân bổ sung). Khi đó trạng thái **giữ NEED_REVISION**, chỉ xóa cán bộ phụ trách; không báo cho phường. Người dân nộp lại → hồ sơ SUBMITTED chưa có cán bộ, cả phường được báo và ai cũng nhận được. Không gỡ thì cán bộ cũ vẫn giữ hồ sơ và nhận thông báo "Có hồ sơ cần tiếp nhận" khi người dân nộp lại.
- **Mới 10/11/2026 — Manager gỡ thay:** POST `/api/v1/manager/applications/{id}/release`, Bearer Manager, policy `workflow.assign.manage`, cùng body `{reason, expectedAssignmentVersion?}`. Chỉ hồ sơ **NEED_REVISION** đang có cán bộ, cùng phường Manager; dùng khi cán bộ phụ trách vắng. Kết quả như trên. Lỗi: 400 `workflow.validation`, 404 ngoài phạm vi, 409 `workflow.invalid_status` (không phải NEED_REVISION), `workflow.not_assigned`, `workflow.assignment_conflict`.
- **PUT `/api/v1/manager/applications/{id}/assignee`** (từ 10/11/2026): chuyển được hồ sơ đã nộp lại (SUBMITTED, vẫn gắn cán bộ cũ) sang cán bộ khác; trạng thái giữ SUBMITTED, cán bộ mới bấm nhận hồ sơ (`/assign`). Trước đây trả 409.

### Manager giao/chuyển

PUT `/api/v1/manager/applications/{id}/assignee`, Bearer role MANAGER + `workflow.assign.manage`:

```json
{"officerId":"00000000-0000-0000-0000-000000000001","reason":"Cân bằng khối lượng công việc","expectedAssignmentVersion":0}
```

`expectedAssignmentVersion` **bắt buộc**, lấy từ summary/detail gần nhất. Lệnh khóa dòng và so sánh version để một yêu cầu giao cũ không biến thành chuyển người sau khi cán bộ vừa nhận. Nếu chưa phân công ở SUBMITTED: chuyển UNDER_REVIEW và ghi ASSIGN. Nếu đang UNDER_REVIEW/NEED_REVISION/DOCUMENTS_READY và có người phụ trách: giữ trạng thái, ghi TRANSFER. Không cho DRAFT/OFFICIALLY_RECEIVED/CANCELLED hoặc hồ sơ cũ không có snapshot nộp. Không thay deadline/pause; không cho Manager xử lý hồ sơ mình nộp.

Cán bộ đích được tra IAM: active, FRONT_DESK_OFFICER, không kiêm MANAGER, cùng phường, không phải công dân nộp hồ sơ. Không ràng buộc lĩnh vực. Trả200 ReviewResultDto;400 `workflow.validation`;403 thiếu quyền;404 ngoài phường/hồ sơ mình;422 `workflow.invalid_assignee`; 422 `workflow.officer_unavailable` (từ 16/12/2026) khi cán bộ đích không đang trong ca làm hoặc đang nghỉ đã duyệt — chọn cán bộ khác đang trong ca;409 `workflow.same_assignee`, `workflow.assignment_conflict`, `workflow.invalid_status`, `workflow.snapshot_missing`;503 `workflow.iam_unavailable` khi chưa xác minh được IAM. Sửa dữ liệu đích hoặc tải lại sau409; khi503 đợi IAM phục hồi.

IAM bổ sung GET `/api/v1/manager/officers/{userId}/assignment-context`: Manager có `workflow.assign.manage` tra cán bộ đích, trả200 `{id,fullName,wardCode}`;403 thiếu quyền,404 cán bộ không hợp lệ/ngoài phạm vi. Workflow chuyển tiếp Bearer; không đọc database IAM trực tiếp. Kiểm tra này phản ánh thời điểm IAM trả lời, không phải transaction phân tán khóa tài khoản giữa hai DB.

### Thông báo và triển khai

Outbox ghi sự kiện `APPLICATION_ASSIGNED`, Version2, thêm `previousOfficerId`, `assignmentAction` CLAIM/RELEASE/ASSIGN/TRANSFER; không mang lý do hoặc PII lên RabbitMQ. Sự kiện này thay cho sự kiện STATUS của cùng thao tác, nên không có thông báo trùng. Người nhận theo từng hành động (người nhận phải còn active; cán bộ phải cùng phường; người nộp hồ sơ không nhận thông báo dành cho cán bộ):

| Hành động | Ai nhận | Tiêu đề / type |
|---|---|---|
| CLAIM (cán bộ tự nhận) | Công dân | "Giấy tờ đang được kiểm tra" / APPLICATION_STATUS_CHANGED |
| ASSIGN (Manager giao mới) | Công dân; cán bộ được giao | Công dân như CLAIM; cán bộ "Hồ sơ được giao cho bạn" / ASSIGNED_OFFICER |
| TRANSFER (Manager chuyển) | Cán bộ mới; cán bộ cũ | "Hồ sơ được giao cho bạn"; "Hồ sơ đã chuyển cho cán bộ khác" / ASSIGNED_OFFICER |
| RELEASE (cán bộ trả lại) | Các cán bộ cùng phường, trừ người vừa trả | "Có hồ sơ cần tiếp nhận" / APPLICATION_STATUS_CHANGED |

Công dân không nhận thông báo khi chuyển người hoặc trả lại, vì trạng thái công dân thấy không đổi theo nghĩa nghiệp vụ. Khi Email:Enabled=true, sự kiện phân công vẫn tạo delivery EMAIL cho cùng danh sách người nhận. Email dùng tiêu đề/nội dung thông báo và template dự phòng, không gọi endpoint email-context của sự kiện STATUS, không đưa lý do phân công nội bộ vào thư. SMS: cán bộ được giao dùng mẫu OFFICER_ASSIGNED, cán bộ cũ dùng OFFICER_UNASSIGNED, nhóm cán bộ khi trả lại dùng OFFICER_SUBMITTED, công dân dùng mẫu trạng thái UNDER_REVIEW (thiếu mẫu thì Blocked, không gửi mẫu khác thay thế).

Lịch sử phân công (`assignmentHistory`, gồm lý do) chỉ có trong response dành cho cán bộ/Manager. Các API của công dân (tạo, xem, cập nhật checklist, nộp, nộp lại, hủy hồ sơ) trả `assignmentHistory: null`; công dân vẫn thấy `assignedOfficerId`/`assignedOfficerName` như trước.

Gateway: route mới `/api/v1/manager/applications/{**catch-all}` → ApplicationWorkflow, khai báo riêng trước route `/api/v1/manager/{**catch-all}` của IAM (cả `appsettings.json` và `appsettings.Production.json`). Gateway phải deploy kèm Workflow, nếu không PUT assignee sẽ bị chuyển sang IAM và trả 404.

Deploy Analytics hỗ trợ Version2 **trước Workflow**, rồi IAM và Workflow cùng migration tương ứng, và Gateway có route mới. Consumer mới vẫn đọc Version1. Không để worker cũ nhận Version2 vì có thể đưa vào dead-letter queue. Chưa triển khai backfill suy đoán, analytics theo lĩnh vực, audit thay đổi assignedCategories hay kiểm tra category mồ côi.

### Đính chính bảo mật phân công và Email — 24/10/2026

Phản hồi dành cho công dân tiếp tục không trả assignmentHistory; history[].reason của hai chuyển trạng thái SUBMITTED → UNDER_REVIEW (nhận/giao) và UNDER_REVIEW → SUBMITTED (trả lại) được đặt NULL, kể cả dữ liệu cũ. Timeline vẫn giữ trạng thái, người thao tác và thời gian. Ghi chú yêu cầu bổ sung ở chuyển sang NEED_REVISION được giữ nguyên. FE không dựa vào reason của thao tác phân công để hiển thị cho công dân.

Các thao tác giao/trả mới chỉ lưu lý do trong application_assignment_history, không sao chép vào application_status_history. Cán bộ/Manager đọc lý do trong assignmentHistory của chi tiết hồ sơ thuộc phạm vi. Không thay route/body/status code/token, không cần migration hay sửa dữ liệu cũ.

Email phân công vẫn được gửi khi bật Email, theo người nhận CLAIM/ASSIGN/TRANSFER/RELEASE đã mô tả. NotificationEmailSource không lấy ngữ cảnh STATUS cho các event này; sender vẫn render template dự phòng và gửi SMTP. Thư chứa thông báo và liên kết hồ sơ, không chứa lý do nội bộ. Chưa gửi Email thật trong lượt sửa này.

### ResubmitCount trong danh sách hồ sơ — 24/10/2026

GET `/api/v1/officer/applications`, GET `/api/v1/officer/applications/pending` và GET `/api/v1/applications` trả `items[].resubmitCount` là số nguyên, mặc định0. Cả ba truy vấn lấy trực tiếp cột resubmit_count, không suy luận từ người phụ trách. Hồ sơ chưa nộp lại trả0, nộp lại thành công lần1 trả1, lần2 trả2. FE dùng số này để hiển thị nhãn gửi lại; không suy luận từ SUBMITTED + assignedOfficerId.

Nộp lại vẫn về SUBMITTED, giữ AssignedOfficerId. Cán bộ phụ trách gọi POST `/api/v1/officer/applications/{id}/assign` để bắt đầu kiểm tra phiên bản mới (UNDER_REVIEW). Không thêm trạng thái RESUBMITTED, không đổi request, phân quyền, HTTP status hay ProblemDetails. Không cần migration. FE đang nhận nullable vẫn tương thích với giá trị số nguyên này.

## Kiểm tra và đối soát lĩnh vực cán bộ — 24/10/2026

PUT `/api/v1/manager/officers/{userId}/categories` giữ body `{"categories":[3,7]}`, quyền/phạm vi hiện hữu và204 khi thành công. IAM kiểm tra các ID với danh sách đầy đủ GET `/api/v1/procedures/categories` của Catalog, không đọc DB chéo service. Vẫn tối đa100 ID dương không trùng; mảng rỗng hợp lệ (phụ trách mọi lĩnh vực).

- ID không tồn tại:400 `iam.invalid_categories`; tải lại danh mục và chọn lại. Catalog thiếu cấu hình, lỗi HTTP/JSON hoặc timeout:503 `iam.catalog_unavailable`; dữ liệu cũ giữ nguyên, thử lại khi Catalog phục hồi. Ngay cả gửi mảng rỗng cũng cần xác minh Catalog trong triển khai hiện tại.
- Thay đổi thật ghi rbac_audit_logs action `OFFICER_CATEGORIES_ASSIGNED`, actor/target/time và details.before/after là các ID đã sắp xếp. Gửi lại cùng tập ID trả204, không thêm audit. Audit dùng endpoint quản trị RBAC hiện có, không mở quyền xem audit cho Manager.
- Xóa lĩnh vực ở Catalog vẫn409 category.in_use nếu còn thủ tục liên kết. Sau khi xóa hợp lệ, IAM worker đối soát danh sách đầy đủ và loại ID không còn tồn tại khỏi assignedCategories. Mỗi lượt tối đa100 tài khoản, mặc định300giây; backlog cần nhiều lượt. Không cam kết dọn ngay tại thời điểm DELETE. Audit hệ thống `OFFICER_CATEGORIES_RECONCILED`, ActorUserId=Guid.Empty, details.source=CATALOG_RECONCILIATION và before/after. Không gửi thông báo hoặc sửa snapshot lĩnh vực của hồ sơ cũ.
- Khi mất hết lĩnh vực, mảng rỗng có nghĩa mọi lĩnh vực theo quy tắc ưu tiên mềm; đây không phải thu hồi quyền. Có thể có ID cũ giữa hai lượt hoặc khi IAM/Catalog tạm lỗi. Lỗi Catalog không được chuyển thành danh sách rỗng; worker giữ dữ liệu và thử sau. Danh sách rỗng200 hợp lệ từ endpoint đầy đủ là Catalog thực sự không còn lĩnh vực.

Cấu hình mới **trên IAM**: `ProcedureCatalog__BaseUrl` trỏ đúng Catalog của cùng môi trường (local thường http://localhost:5002/, Docker đã cấu hình http://procedure-catalog:8080/, Azure dùng URL HTTPS của Catalog). `CategoryReconciliation__Enabled=true`, `CategoryReconciliation__IntervalSeconds=300` (giới hạn30..86400). BaseUrl mẫu để trống để không âm thầm trỏ sang môi trường khác; thiếuURL sẽ503 khi gán và worker chỉ log lỗi chung. HTTP timeout10s, không redirect. Không cần migration; dùng users.assigned_categories và rbac_audit_logs hiện hữu. Deploy IAM kèm cấu hình mới trước khi FE dùng tính năng.



## Quản trị thông báo lỗi và đối soát SMS — 24/10/2026

> ⚠️ Từ 29/10/2026 (SMS-REMOVE-01) phần SMS (đối soát, `acknowledgeSmsCost`, trạng thái Dispatching/Unknown của SMS) đã gỡ; các phần IN_APP/EMAIL vẫn đúng.

Dành cho **IT_ADMIN** để xem các lượt gửi thông báo (delivery) bị lỗi, đối soát SMS chưa rõ kết quả với eSMS và gửi lại có kiểm soát. Không dành cho FE công dân, cán bộ hay Manager. Mọi API cần Bearer, role IT_ADMIN (IAM xác minh lại mỗi request) và quyền:

- `notifications.deliveries.read`: xem danh sách, chi tiết, lịch sử thao tác.
- `notifications.deliveries.manage`: gửi lại và đối soát.

Hai quyền được seed cho IT_ADMIN qua migration IAM `20261024090000_NotificationDeliveryAdministration` (SQL: `docs/sql/iam-notification-delivery-permissions.sql`). Quyền được đọc lại từ IAM mỗi request, nên không cần đăng nhập lại sau khi seed. Gateway có route riêng `/api/v1/admin/notification-deliveries` trỏ về AnalyticsSystem, ưu tiên hơn route `/api/v1/admin/...` của IAM.

### Trạng thái delivery

| State | Nghĩa | Thao tác được phép |
|---|---|---|
| Pending | Đang chờ worker gửi | Chỉ xem |
| Dispatching | SMS đã được đánh dấu trước khi gọi eSMS; treo quá 15 phút thường do worker dừng giữa chừng | Đối soát (sau 15 phút) |
| Sent / Sandbox | Nhà cung cấp đã nhận (Sent không chứng minh điện thoại đã nhận) | Chỉ xem |
| Unknown | SMS lỗi, không rõ eSMS đã nhận hay chưa | Đối soát |
| Blocked | Bị chặn do kênh tắt/thiếu cấu hình/thiếu mẫu, hoặc đã đối soát là eSMS không nhận | Gửi lại |
| Dead | Hết 10 lần thử (IN_APP/EMAIL) | IN_APP/EMAIL: gửi lại; SMS: đối soát trước |
| Suppressed | Người nhận không còn hợp lệ (khóa tài khoản, đổi phường…) | Chỉ xem, không gửi lại |

### GET `/api/v1/admin/notification-deliveries`

Query: `state` (một trong các state trên), `channel` (IN_APP/EMAIL/SMS), `notificationId`, `externalMessageId` (mã eSMS, chữ/số/_/-, tối đa 100), `page` (1..1000000, mặc định 1), `pageSize` (1..100, mặc định 20). Không truyền `state` thì chỉ trả các lượt cần xử lý: Dead, Blocked, Unknown, Dispatching. Sắp xếp `updatedAt` giảm dần.

200 `{items, page, pageSize, total}`; mỗi item: `id, notificationId, channel, state, attempts, nextAttemptAt, errorCode, sentAt, provider, externalMessageId, isSandbox, revision, updatedAt, providerRequestId`. `providerRequestId` chính là RequestId đã gửi sang eSMS (ID delivery dạng 32 ký tự hex), dùng để tra trên trang quản trị eSMS. Bộ lọc sai trả 400 `notifications.validation`.

### GET `/api/v1/admin/notification-deliveries/{id}` và `/{id}/audit`

Chi tiết trả 200 cùng DTO trên, 404 `notifications.delivery_not_found`. `/audit?page=&pageSize=` trả 200 mảng `id, actorId, action, beforeState, afterState, beforeAttempts, beforeRevision, afterRevision, reason, reference, beforeMessageId, afterMessageId, createdAt`, mới nhất trước. `action` là `REPLAY`, `SMS_ACCEPTED`, `SMS_NOT_ACCEPTED` hoặc `SMS_UNRESOLVED`.

### POST `/api/v1/admin/notification-deliveries/{id}/replay`

```json
{ "expectedRevision": "GUID revision vừa đọc", "reason": "Đã sửa cấu hình SMTP", "acknowledgeDuplicateRisk": true, "acknowledgeSmsCost": false }
```

Đưa delivery về Pending để worker gửi lại, dùng thông tin liên hệ **hiện tại** của người nhận.

- `reason` 5–500 ký tự; `acknowledgeDuplicateRisk` phải là `true` vì người nhận có thể đã nhận bản trước.
- Chỉ Blocked hoặc Dead. SMS chỉ được gửi lại khi Blocked; SMS Dead/Unknown/Dispatching phải đối soát trước.
- Kênh phải đang bật (`Email:Enabled`, `Sms:Enabled`). SMS khi `Sms:Sandbox=0` (gửi thật, mất phí) cần `acknowledgeSmsCost: true`.
- Số lần thử đặt lại 0 để worker có lại đủ lượt retry; số cũ lưu ở `beforeAttempts` trong audit, mã nhà cung cấp cũ ở `beforeMessageId`.

202 kèm DTO mới (revision mới). API không gửi ngay; xem kết quả bằng GET chi tiết sau đó. Lỗi: 400 `notifications.validation`, `notifications.sms_cost_ack_required`; 404; 409 `notifications.revision_conflict` (người khác vừa thao tác, tải lại), `notifications.delivery_busy` (worker đang xử lý, thử lại sau), `notifications.invalid_state`, `notifications.reconciliation_required`, `notifications.channel_disabled`.

### POST `/api/v1/admin/notification-deliveries/{id}/sms-reconciliation`

> ⚠️ **Đã gỡ ngày 29/10/2026 (SMS-REMOVE-01).** Mục này chỉ còn giá trị lịch sử; xem mục SMS-REMOVE-01 ở cuối tài liệu.

```json
{ "expectedRevision": "GUID", "outcome": "ACCEPTED", "reference": "eSMS portal 24/10 09:30", "reason": "Đã đối chiếu SMSID trên eSMS", "providerMessageId": "abc123" }
```

Ghi lại kết quả người vận hành **đã tự kiểm tra trên eSMS**; API không gọi eSMS. Chỉ cho SMS ở Unknown, Dead, hoặc Dispatching đã treo ít nhất 15 phút.

- `ACCEPTED`: cần `providerMessageId` và chế độ gửi đã biết; chuyển Sent (hoặc Sandbox), ghi mã eSMS, errorCode `sms.manually_reconciled`.
- `NOT_ACCEPTED`: chuyển Blocked (`sms.confirmed_not_accepted`); sau đó mới được gửi lại.
- `UNRESOLVED`: giữ Unknown (`sms.reconciliation_unresolved`) để kiểm tra tiếp.

`reference` 5–200 ký tự (nơi đối chiếu), `reason` 5–500 ký tự. 200 kèm DTO mới. Lỗi: 400 `notifications.validation`; 404; 409 `notifications.revision_conflict`, `notifications.delivery_busy`, `notifications.invalid_state`, `notifications.dispatch_active` (Dispatching chưa đủ 15 phút).

### Lỗi chung và cách dùng đúng

- 401 thiếu/sai token; 403 `analytics.forbidden` (không phải IT_ADMIN) hoặc `notifications.forbidden` (thiếu quyền); 503 `analytics.iam_unavailable` khi IAM chưa xác minh được, thử lại sau.
- Luôn đọc chi tiết để lấy `revision` mới nhất ngay trước khi thao tác; không tự retry với revision cũ.
- Không dùng gửi lại để thử SMS thật. Chưa có hạn mức chi phí SMS toàn hệ thống; mỗi lần gửi lại SMS thật đều tính phí.

### Triển khai

1. Chạy `docs/sql/iam-notification-delivery-permissions.sql` trên DB IAM.
2. Chạy `docs/sql/notification-delivery-administration.sql` trên DB Notifications (cần đã có `20261023150528_EsmsNotificationDelivery`). Script thêm `revision`, `updated_at` cho `notification_deliveries` và bảng `notification_delivery_audits`. **Phải chạy trước khi deploy AnalyticsSystem mới**, nếu không mọi lần lưu delivery sẽ lỗi và toàn bộ luồng thông báo dừng.
3. Deploy AnalyticsSystem, rồi Gateway có route mới.


## TASK-28 — Knowledge Base cho trợ lý AI (24/10/2026)

Knowledge Base là kho tài liệu mà chatbot sẽ dùng để trả lời có dẫn nguồn ở TASK-29. TASK-28 làm phần **nhập tài liệu, chia đoạn và quản lý nguồn**. Chưa tạo vector (embedding), chưa tìm kiếm và chatbot **chưa** dùng kho này: chat hiện tại vẫn gọi Gemini trực tiếp như trước.

**Ai dùng:** PROCEDURE_MANAGER hoặc IT_ADMIN có quyền `knowledge.manage`. IAM được hỏi lại vai trò và quyền ở mỗi request, nên đổi quyền có hiệu lực ngay, không cần đăng nhập lại. Công dân, cán bộ một cửa và Manager không gọi các API này.

**Nguồn tài liệu:**

| sourceType | Cách tạo | Sửa nội dung |
|---|---|---|
| PROCEDURE | Đồng bộ từ thủ tục đang áp dụng trong Procedure Catalog | Không; sửa thủ tục rồi đồng bộ lại |
| MANUAL_TEXT | Nhập văn bản | Có |
| FAQ | Nhập hỏi–đáp, mỗi cặp cách nhau một dòng trống, ví dụ `Hỏi: …` / `Đáp: …` | Có |
| PDF_FILE | Tải PDF có lớp chữ | Không; chỉ đổi tiêu đề, tải PDF mới nếu cần |

**Chia đoạn:** tách theo đoạn văn và tiêu đề mục (dòng bắt đầu bằng `#`, kết thúc bằng `:`, `Chương/Mục/Điều/Phần …`, số La Mã hoặc số thứ tự đứng riêng, hoặc viết hoa toàn bộ). Mỗi đoạn khoảng 1.200 ký tự, không quá 1.500, đoạn sau lặp lại tối đa 200 ký tự cuối của đoạn trước nếu cắt giữa một mục, không lặp sang mục mới. Mỗi đoạn lưu `heading` là đường dẫn mục, ví dụ `Trường hợp và trình tự thực hiện › Thông thường`. Cùng nội dung và cùng phiên bản chia đoạn (`chunkingVersion`) luôn cho cùng kết quả. Nội dung được chuẩn hóa Unicode NFC, bỏ ký tự điều khiển, gộp dòng trống thừa; tối đa 200.000 ký tự và 500 đoạn mỗi tài liệu.

Tất cả API dưới đây có tiền tố `/api/v1/ai/knowledge`, Bearer bắt buộc. Thao tác sửa, bật/tắt và chia lại cần `expectedRevision` lấy từ lần đọc gần nhất.

### GET `/documents`

Query: `search` (tìm trong tiêu đề và nguồn, tối đa 200 ký tự), `sourceType`, `isActive`, `procedureId`, `pageNumber` (1..100000, mặc định 1), `pageSize` (1..100, mặc định 20). Sắp xếp `updatedAt` giảm dần.

200 `{items, pageNumber, pageSize, totalCount}`; mỗi item: `id, title, sourceType, procedureId, sourceReference, sourceVersion, status, isActive, chunkCount, contentLength, revision, createdAt, updatedAt, chunkedAt`. `status` hiện chỉ có `CHUNKED` (đã chia đoạn, chờ tạo vector ở TASK-29). Bộ lọc sai trả 400 `knowledge.validation`.

### GET `/documents/{id}` và `/documents/{id}/chunks`

Chi tiết trả 200 kèm `content` đầy đủ, `contentSha256`, `chunkingVersion`, `createdBy`, `updatedBy`; 404 `knowledge.not_found`. `/chunks?pageNumber=&pageSize=` trả các đoạn theo thứ tự: `id, chunkIndex, heading, content, charCount, contentSha256`. Dùng để người quản lý xem trước chatbot sẽ đọc được gì.

### POST `/documents` — văn bản hoặc FAQ

```json
{ "title": "Hỏi đáp đăng ký khai sinh", "sourceType": "FAQ", "content": "Hỏi: Cần mang gì?\nĐáp: Mang tờ khai và giấy chứng sinh.\n\nHỏi: Mất bao lâu?\nĐáp: Trong ngày làm việc.", "procedureId": null }
```

`sourceType` chỉ nhận `MANUAL_TEXT` hoặc `FAQ`. Tiêu đề 3–500 ký tự; nội dung ít nhất 20 ký tự sau chuẩn hóa. `procedureId` tùy chọn để gắn tài liệu với một thủ tục; nếu có, thủ tục phải đang áp dụng trong Catalog. 201 kèm chi tiết tài liệu và header Location. Lỗi: 400 `knowledge.validation`; 422 `knowledge.procedure_not_found`, `knowledge.content_too_long`, `knowledge.too_many_chunks`, `knowledge.empty_content`; 503 `knowledge.catalog_unavailable` khi phải kiểm tra procedureId mà Catalog không phản hồi.

### POST `/documents/pdf` — tải PDF

`multipart/form-data`: `file` (bắt buộc, PDF tối đa 10 MiB, 1–100 trang), `title` (tùy chọn, mặc định là tên file), `procedureId` (tùy chọn). Chỉ đọc lớp chữ của PDF; **không lưu file gốc**, chỉ lưu văn bản đọc được và tên file trong `sourceReference`. PDF scan chỉ có ảnh bị từ chối, không tạo tài liệu rỗng.

201 kèm chi tiết; nếu có trang không đọc được chữ thì `warnings` liệt kê số trang, và nội dung các trang đó không có trong Knowledge Base. Lỗi: 400 thiếu file; 413 `knowledge.pdf_too_large`; 415 `knowledge.pdf_invalid` (không phải PDF); 422 `knowledge.pdf_no_text`, `knowledge.pdf_unreadable`, `knowledge.pdf_page_limit`, `knowledge.content_too_long`. Không dùng FormData tự đặt boundary.

### PUT `/documents/{id}`

```json
{ "expectedRevision": "GUID", "title": "Tiêu đề mới", "content": "Nội dung mới (bỏ trống nếu chỉ đổi tiêu đề)" }
```

MANUAL_TEXT/FAQ: đổi tiêu đề và/hoặc nội dung; đổi nội dung thì chia đoạn lại ngay. PDF_FILE: chỉ đổi tiêu đề. PROCEDURE: không sửa được (409 `knowledge.source_not_editable`). 200 kèm chi tiết mới (revision mới). Lỗi: 400; 404; 409 `knowledge.revision_conflict` (người khác vừa sửa, tải lại), `knowledge.source_not_editable`; 422 như khi tạo.

### POST `/documents/{id}/activation`

```json
{ "expectedRevision": "GUID", "isActive": false }
```

Ngừng hoặc dùng lại tài liệu. Tài liệu ngừng dùng vẫn được giữ, chỉ không được dùng cho chatbot ở TASK-29. Không có API xóa hẳn. 200; 409 `knowledge.no_change` nếu trạng thái đã đúng như yêu cầu, `knowledge.revision_conflict`.

### POST `/documents/{id}/rechunk`

Body `{ "expectedRevision": "GUID" }`. Chia đoạn lại từ nội dung đang lưu, dùng khi phiên bản chia đoạn thay đổi. 200 kèm chi tiết mới.

### POST `/procedures/{procedureId}/sync` — đồng bộ một thủ tục

Không body. Đọc thủ tục từ API công khai của Procedure Catalog, dựng văn bản theo các mục (thông tin chung, cách thức thực hiện, trường hợp và trình tự, thành phần hồ sơ, biểu mẫu, kết quả, căn cứ pháp lý) rồi chia đoạn. Mỗi thủ tục chỉ có một tài liệu PROCEDURE.

200 `{outcome, document}` với `outcome`:
- `CREATED`: lần đầu đồng bộ.
- `UPDATED`: nội dung thủ tục đã đổi, đã chia đoạn lại.
- `UNCHANGED`: không đổi gì (chỉ cập nhật `sourceVersion` nếu Catalog có thời điểm sửa mới).
- `DEACTIVATED`: thủ tục đã bị xóa hoặc ngừng áp dụng trong Catalog, tài liệu được ngừng dùng.
- `REACTIVATED` (từ 02/12/2026, KB-STALE-02): thủ tục đang công khai trở lại, tài liệu trước đó bị **hệ thống** tắt vì thủ tục bị ẩn nay được dùng lại. Nội dung không đổi thì giữ nguyên đoạn và embedding (không gọi AI); nội dung đổi thì đã chia đoạn lại như `UPDATED`.

Tiêu đề tài liệu là tên thủ tục đã gộp về một dòng (xuống dòng/tab thành dấu cách, KB-TITLE-01), nên thủ tục có tên bóc từ bảng PDF bị ngắt dòng vẫn đồng bộ được; đồng bộ lại không bị coi là đổi tiêu đề.

**Bật lại khi đồng bộ (từ 02/12/2026, KB-STALE-02):** mỗi tài liệu có `inactiveReason` (trong danh sách và chi tiết): `null` khi đang dùng; `PROCEDURE_UNPUBLISHED` khi hệ thống tắt vì thủ tục bị ẩn; `MANUAL` khi Quản lý thủ tục tự tắt bằng `/activation`. Đồng bộ một thủ tục hoặc "Đồng bộ tất cả" mà Catalog xác nhận thủ tục đang công khai sẽ **tự bật lại** tài liệu `PROCEDURE_UNPUBLISHED` (FE hiện nhãn "Theo thủ tục"). Tài liệu `MANUAL` vẫn ngừng; chỉ bật bằng `/activation` với `isActive: true` (FE nên hiện nút "Dùng lại" cho `MANUAL`). Dữ liệu cũ: migration gán `PROCEDURE_UNPUBLISHED` cho mọi nguồn PROCEDURE đang ngừng và `MANUAL` cho nguồn khác. Không có tác vụ nền tự bật lại hay tự đồng bộ nội dung, nên không phát sinh lượt gọi AI ngoài thao tác Đồng bộ người dùng bấm. **Từ 25/11/2026 (KB-STALE-01):** AIOCR tự chạy mỗi `Knowledge:StaleCheckMinutes` phút (mặc định 60; 0 = tắt) một lượt chỉ **tắt** nguồn loại PROCEDURE của thủ tục đã ẩn/ngừng áp dụng — không cần bấm "Đồng bộ tất cả", không tạo/cập nhật nguồn, không gọi AI, chỉ tắt khi danh sách Catalog đầy đủ và Catalog xác nhận lại từng thủ tục. Nguồn PDF/văn bản/FAQ không bị đụng tới (Quản lý thủ tục tự ngừng dùng). Lỗi: 404 `knowledge.procedure_not_found` (thủ tục không có trong Catalog và chưa từng đồng bộ); 502 `knowledge.catalog_invalid_response`; 503 `knowledge.catalog_unavailable`, `knowledge.catalog_not_configured`.

### POST `/procedures/sync` — đồng bộ toàn bộ

Không body. Lấy danh sách thủ tục đang áp dụng (tối đa 1.000), đồng bộ từng thủ tục, sau đó ngừng dùng tài liệu của các thủ tục không còn trong danh sách. Bước ngừng dùng **chỉ chạy khi danh sách đầy đủ** (`complete: true`), để lỗi mạng giữa chừng không tắt nhầm tài liệu. 200 `{scanned, created, updated, unchanged, deactivated, failed, complete, failedProcedureIds, reactivated}` (`reactivated` từ 02/12/2026: số tài liệu được bật lại theo KB-STALE-02). Thủ tục lỗi được bỏ qua và liệt kê trong `failedProcedureIds`; gọi lại sau. Request có thể chạy lâu khi nhiều thủ tục, không gọi song song nhiều lần.

### Lỗi chung

401 thiếu/sai token hoặc `auth.session_revoked`; 403 `knowledge.forbidden` (không phải PROCEDURE_MANAGER/IT_ADMIN hoặc thiếu `knowledge.manage`); 503 `knowledge.iam_unavailable` khi chưa xác minh được quyền; 503 `knowledge.database_unavailable` khi database AIOCR chưa sẵn sàng hoặc chưa chạy migration. Lỗi trả ProblemDetails có `code` và `traceId`.

### Triển khai

1. Chạy `docs/sql/iam-knowledge-permission.sql` trên DB IAM (seed `knowledge.manage` cho PROCEDURE_MANAGER và IT_ADMIN).
2. Chạy `docs/sql/aiocr-knowledge-base.sql` trên DB AIOCR (cần đã có migration `20261021080951_ChatSessions`). Không cần pgvector.
3. Cấu hình AIOCR `Services__ProcedureCatalog__BaseUrl` trỏ Catalog cùng môi trường (Compose đã có `http://procedure-catalog:8080/`) và `Iam__BaseUrl` đúng địa chỉ IAM.
4. Deploy AIOCR, rồi Gateway có route mới `/api/v1/ai/knowledge/{**catch-all}`.


## TASK-29 — Tìm kiếm vector và chatbot RAG có dẫn nguồn (24/10/2026)

TASK-29 nối Knowledge Base (TASK-28) vào chatbot: mỗi đoạn được tạo vector (embedding), câu hỏi của công dân được so khớp với các đoạn, và chatbot chỉ trả lời dựa trên các đoạn tìm được, kèm trích dẫn nguồn. **Mặc định tắt cả hai**, nên khi chưa bật thì chatbot hoạt động y như trước và không phát sinh chi phí embedding.

### Hai công tắc cấu hình (AIOCR)

| Cấu hình | Mặc định | Tác dụng |
|---|---|---|
| `Knowledge:EmbeddingEnabled` | false | Bật worker tạo vector và API tìm thử. Gọi Gemini embedding (tính phí) bằng `Gemini:Key` hiện có |
| `Knowledge:RagEnabled` | false | Chat chuyển sang chế độ trả lời dựa trên nguồn. Cần bật cả `EmbeddingEnabled` và `Assistant:Enabled` |
| `Knowledge:EmbeddingModel` | gemini-embedding-001 | Model embedding |
| `Knowledge:EmbeddingDimensions` | 768 | Số chiều, chỉ nhận 768, 1536 hoặc 3072 |
| `Knowledge:TopK` | 5 | Số đoạn tối đa đưa cho chatbot (1–10) |
| `Knowledge:MinScore` | 0.55 | Độ tương đồng cosine tối thiểu để coi là liên quan (0–1) |
| `Knowledge:MaxIndexedChunks` | 20000 | Giới hạn số đoạn tìm kiếm trong bộ nhớ |
| `Knowledge:WorkerIntervalSeconds` | 10 | Chu kỳ worker khi không có việc |
| `Knowledge:MaxEmbeddingAttempts` | 5 | Số lần thử lại tối đa khi tạo vector lỗi |

Docker Compose: `AIOCR_KNOWLEDGE_EMBEDDING_ENABLED`, `AIOCR_KNOWLEDGE_RAG_ENABLED`. Đổi model hoặc số chiều thì worker tự tạo lại vector cho mọi tài liệu (vector khác "chữ ký" model@số chiều không bao giờ được so với nhau).

**Thứ tự bật đúng:** (1) đồng bộ/nhập tài liệu; (2) bật `EmbeddingEnabled`, chờ `index-status` cho thấy tài liệu đã `EMBEDDED`; (3) dùng API tìm thử để kiểm tra chất lượng nguồn và ngưỡng `MinScore`; (4) mới bật `RagEnabled`.

### Tạo vector (worker chạy nền)

Worker lấy lần lượt từng tài liệu **đang dùng** có trạng thái `CHUNKED`, `EMBEDDING_FAILED` đến hạn thử lại, hoặc `EMBEDDED` theo model cũ; gửi tối đa 50 đoạn mỗi lần gọi; xong thì chuyển `EMBEDDED`. Lỗi thì chuyển `EMBEDDING_FAILED`, ghi mã lỗi vào `embeddingError` và thử lại sau 2, 4, 8… phút (tối đa 60 phút), dừng sau `MaxEmbeddingAttempts` lần. Các đoạn đã có vector trước khi lỗi được giữ, lần sau chỉ làm phần còn lại. Sửa nội dung hoặc chia đoạn lại sẽ đưa tài liệu về `CHUNKED` để tạo vector mới. Worker không đổi `revision` của tài liệu, nên không làm hỏng thao tác sửa đang dở của người quản lý.

Chi tiết tài liệu (GET `/api/v1/ai/knowledge/documents/{id}`) có thêm `embeddingModel, embeddingAttempts, nextEmbeddingAt, embeddingError, embeddedAt`. `status` nay có thể là `CHUNKED`, `EMBEDDED`, `EMBEDDING_FAILED`.

### API quản lý mới (PROCEDURE_MANAGER/IT_ADMIN + `knowledge.manage`)

- **GET `/api/v1/ai/knowledge/index-status`** → 200 `{embeddingEnabled, ragEnabled, embeddingSignature, activeDocuments, chunked, embedded, embeddingFailed, inactive, searchableChunks, maxIndexedChunks, minScore, topK}`. Dùng để biết đã sẵn sàng bật RAG chưa.
- **POST `/api/v1/ai/knowledge/documents/{id}/reindex`** body `{ "expectedRevision": "GUID" }` → 200. Xóa vector của tài liệu và đưa về `CHUNKED` để worker tạo lại, kể cả khi đã hết lượt thử lại. 409 `knowledge.revision_conflict`.
- **POST `/api/v1/ai/knowledge/search`** body `{ "query": "đăng ký khai sinh cần gì", "topK": 5 }` → 200 mảng `{rank, documentId, title, sourceType, procedureId, chunkId, heading, content, score}`, chỉ gồm các đoạn đạt `MinScore` của tài liệu đang dùng. `query` 2–1000 ký tự, `topK` 1–10. Mỗi lần gọi tạo một embedding (tính phí). Lỗi 400 `knowledge.validation`; 503 `knowledge.embedding_disabled`, `knowledge.embedding_not_configured`, `knowledge.embedding_unavailable`, `knowledge.index_too_large`; 502 `knowledge.embedding_invalid`.

### Thay đổi với chatbot công dân

`POST /api/v1/ai/chat/completions` giữ nguyên request. Response thêm hai trường (FE cũ đọc bỏ qua được):

```json
{
  "conversationId": "GUID",
  "answer": "Bạn cần tờ khai đăng ký khai sinh [1] và giấy chứng sinh [1]. Thời hạn giải quyết trong ngày [2].",
  "relatedProcedures": [ { "procedureId": "GUID", "title": "Đăng ký khai sinh" } ],
  "citations": [
    { "index": 1, "documentId": "GUID", "title": "Đăng ký khai sinh", "sourceType": "PROCEDURE", "procedureId": "GUID", "chunkId": "GUID", "heading": "Thành phần hồ sơ", "score": 0.81 }
  ],
  "grounded": true
}
```

- **RagEnabled = false:** như trước — `grounded: false`, `citations: null`, `relatedProcedures: []`.
- **RagEnabled = true và tìm được nguồn:** chatbot chỉ trả lời từ các đoạn tìm được, đánh số `[1]`, `[2]` theo `citations[].index`. `citations` chỉ gồm nguồn được nhắc trong câu trả lời; `relatedProcedures` là các thủ tục (không trùng) trong `citations`; `grounded: true`. Nếu câu trả lời không ghi số nguồn nào (nguồn tìm được không liên quan, chatbot trả lời "chưa đủ thông tin") thì `citations: null`, `relatedProcedures: []`, `grounded: false` (CHAT-CITE-01, từ 12/11/2026; trước đây trả mọi nguồn đã dùng). FE không hiển thị khối "nguồn tham khảo" khi `citations` null. Từ 26/11/2026 (CHAT-CITE-02), câu trả lời cũ có thể chứa dạng gộp `[7, 9]`; Backend tính đủ cả hai nguồn. Câu trả lời mới được yêu cầu viết `[7][9]`. Nếu FE biến số trong câu trả lời thành liên kết, cần nhận cả hai dạng.
- **RagEnabled = true nhưng không có đoạn nào đạt ngưỡng:** **không gọi Gemini**; trả câu cố định `"Mình chưa tìm thấy hướng dẫn phù hợp cho câu hỏi của bạn. Bạn có thể tra cứu trong danh mục Thủ tục hành chính trên WardMate hoặc hỏi Bộ phận Một cửa của phường/xã bạn đã chọn."`, `grounded: false`, `citations: null`.

FE nên hiển thị `[n]` thành liên kết tới `citations[n]` (tiêu đề tài liệu, mục), và nếu có `procedureId` thì mở trang chi tiết thủ tục. Không hiển thị `score` cho công dân như độ tin cậy pháp lý.

`GET /api/v1/ai/chat/sessions/{sessionId}/messages`: mỗi tin nhắn thêm `citations` (null với câu hỏi và câu trả lời không dựa trên nguồn), để mở lại lịch sử vẫn thấy nguồn.

Lỗi mới của chat khi bật RAG: 503 `knowledge.embedding_disabled` (bật RAG mà chưa bật embedding), `knowledge.embedding_unavailable`, `knowledge.index_too_large`; 502 `knowledge.embedding_invalid`. Các lỗi chat cũ giữ nguyên.

### Triển khai

1. Đã chạy xong phần triển khai TASK-28.
2. Chạy `docs/sql/aiocr-knowledge-retrieval.sql` trên DB AIOCR (thêm cột vector `real[]`, trạng thái tạo vector, `chat_messages.citations`). **Không cần pgvector.**
3. Deploy AIOCR với hai công tắc để `false`, rồi bật theo thứ tự ở trên.



## Yêu cầu FE 26/10/2026 — danh sách, thống kê phân công, lịch sử thao tác (WORKFLOW-FE-1026)

Phần này làm mục 2, 3, 4, 5 trong bản yêu cầu FE ngày 26/10. Không đổi route/body/status code cũ; chỉ thêm trường cuối DTO và hai endpoint mới. Cần chạy `docs/sql/workflow-applicant-name-activity.sql` (migration `20261029005650_ApplicantNameAndActivity`) và deploy Gateway kèm Workflow.

### Danh sách cán bộ/Manager không còn bản nháp (mục 3)

GET `/api/v1/officer/applications` nay chỉ trả hồ sơ **đã từng nộp**: bỏ `DRAFT` và bỏ hồ sơ có `submittedAt = null` (gồm bản nháp công dân tự hủy thành `CANCELLED`). Áp dụng cả khi FE không gửi `status`. Gửi `status=DRAFT` trả trang rỗng (200, `total: 0`), không báo lỗi. Hồ sơ đã nộp rồi mới hủy vẫn hiện như cũ. `/pending` không đổi (vốn chỉ lấy SUBMITTED/UNDER_REVIEW). FE có thể bỏ workaround tự gửi `Status=…`.

### `applicantName` (mục 2)

- Thêm `applicantName` (string, có thể `null`) ở **cuối** `items[]` của GET `/api/v1/officer/applications`, `/pending` và GET `/api/v1/applications`; chi tiết `ApplicationDto` (cán bộ và công dân) cũng có trường này ở cuối.
- Giá trị là **snapshot họ tên hồ sơ cá nhân IAM** (`fullName` của access-context) lúc công dân nộp và mỗi lần nộp lại. Nếu IAM chưa có họ tên thì giữ giá trị cũ (hoặc `null`). Không lấy từ body FE, không chứa CCCD hay số điện thoại.
- Hồ sơ cũ giữ `null` đến lần nộp lại tiếp theo; FE hiển thị "Công dân". Workflow không đọc DB IAM nên không tự backfill.
- FE bỏ được vòng gọi chi tiết từng dòng để lấy tên.

```json
{ "id": "…", "applicationCode": "HS-20261024-00000037", "status": "SUBMITTED", "resubmitCount": 0, "assignmentVersion": 1, "applicantName": "Nguyễn Đức Anh" }
```

### GET `/api/v1/manager/applications/assignment-summary` (mục 4)

- **Mục đích:** một request cho màn "Giám sát hồ sơ" thay cho 2 + N request `pageSize=1`.
- **Ai dùng:** Bearer role MANAGER + `workflow.assign.manage`. Phường lấy từ IAM access-context, không nhận ward từ FE. Loại hồ sơ do chính Manager nộp.
- **Kết quả 200:**

```json
{ "unassignedSubmitted": 4, "overdue": 2, "officers": [ { "officerId": "…", "activeCount": 3, "overdueCount": 1 } ] }
```

- `unassignedSubmitted`: hồ sơ `SUBMITTED` chưa có người phụ trách.
- `overdue`: cùng quy tắc với bộ lọc `overdue=true` (dùng chung một hàm trong code).
- `officers[]`: chỉ cán bộ đang có hồ sơ, sắp `activeCount` giảm dần. `activeCount` đếm hồ sơ có `assignedOfficerId` ở `UNDER_REVIEW`, `NEED_REVISION`, `DOCUMENTS_READY` **và `SUBMITTED`** (hồ sơ công dân nộp lại quay về SUBMITTED nhưng vẫn giữ cán bộ cũ, nên vẫn là việc của cán bộ đó). `overdueCount` là số hồ sơ quá hạn trong nhóm đó. Cán bộ không có trong mảng = 0.
- **Lỗi:** 401 token sai; 403 thiếu role/quyền hoặc tài khoản không có phường; 503 `application.iam_unavailable` khi IAM lỗi (mã do middleware hiện có trả, không phải `workflow.iam_unavailable`). Gọi lại sau khi IAM phục hồi.
- **Gateway:** dùng route sẵn có `/api/v1/manager/applications/{**catch-all}`.

### GET `/api/v1/officer/activity` (mục 5)

- **Mục đích:** màn "Lịch sử xử lý" của cán bộ lấy dữ liệu thật từ server thay cho lưu tạm trên trình duyệt.
- **Ai dùng:** Bearer có `workflow.queue.read` (FRONT_DESK_OFFICER hoặc MANAGER). Mặc định trả thao tác của **chính người gọi**. Manager truyền `officerId` để xem cán bộ khác; cán bộ thường truyền `officerId` khác mình → 403 `workflow.forbidden`.
- **Query:** `page` (≥1, mặc định 1), `pageSize` (1–100, mặc định 20), `from`, `to` (ISO 8601, lọc theo `createdAt`), `action`, `officerId`.
  - `action`: `CLAIM`, `RELEASE`, `ASSIGN`, `TRANSFER` (lọc lịch sử phân công) hoặc một trạng thái đích `SUBMITTED`, `UNDER_REVIEW`, `NEED_REVISION`, `DOCUMENTS_READY`, `OFFICIALLY_RECEIVED`, `CANCELLED` (lọc lịch sử trạng thái). Không phân biệt hoa thường.
  - `page × pageSize` tối đa 5000. Muốn xem cũ hơn thì thu hẹp `from`/`to`.
- **Phạm vi:** chỉ hồ sơ thuộc **phường hiện tại** của người gọi, không gồm hồ sơ cán bộ đó tự nộp. Manager chỉ xem được thao tác trên hồ sơ trong phường mình; truyền `officerId` của cán bộ phường khác thì trả rỗng.
- **Kết quả 200** (sắp `createdAt` giảm dần):

```json
{
  "items": [
    { "id": "…", "source": "STATUS", "action": "NEED_REVISION", "applicationId": "…", "applicationCode": "HS-20261024-00000035",
      "procedureTitle": "Thủ tục đăng ký khai tử", "applicantName": "Nguyễn Đức Anh", "reason": "Thiếu chữ ký", "createdAt": "2026-10-24T11:29:00Z" }
  ],
  "page": 1, "pageSize": 20, "total": 37
}
```

- `source`: `STATUS` (lịch sử trạng thái, `action` = trạng thái đích) hoặc `ASSIGNMENT` (lịch sử phân công, `action` = CLAIM/RELEASE/ASSIGN/TRANSFER). `id` là id của dòng lịch sử nguồn.
- Một thao tác có thể sinh **hai dòng**: cán bộ tự nhận ghi cả `ASSIGNMENT/CLAIM` và `STATUS/UNDER_REVIEW`; Manager giao mới ghi `ASSIGNMENT/ASSIGN` và `STATUS/UNDER_REVIEW`. FE có thể gộp theo `applicationId` + thời gian nếu muốn.
- `reason` là lý do nội bộ (yêu cầu bổ sung, trả/giao/chuyển). Thao tác giao/trả mới không có lý do ở dòng STATUS (lý do nằm ở dòng ASSIGNMENT). API này chỉ dành cho cán bộ/Manager.
- **Lỗi:** 400 `workflow.validation` (page/pageSize sai, from > to, action sai, `officerId` là GUID rỗng); 401; 403 `workflow.forbidden` hoặc thiếu quyền/phường; 503 `application.iam_unavailable`.
- **Gateway:** route mới `officer-activity-v1` `/api/v1/officer/activity` → ApplicationWorkflow (cả `appsettings.json` và `appsettings.Production.json`).

### Chưa làm trong lượt này

Mục 1 (bật RabbitMQ/worker trên Azure), mục 6 (minReplicas, cache access-context, cache quyền DocumentForm, Application Insights) và mục 7 (xác nhận image/migration đang chạy trên Azure) cần Antigravity/hạ tầng. Cache access-context: đã làm ngày 30/10/2026, xem mục ACCESS-CACHE-01 ở cuối tài liệu.


## Rút nhận xét OPEN của cán bộ trước — 29/10/2026 (WORKFLOW-COMMENT-01)

### Vấn đề được sửa

Xác nhận giấy tờ sẵn sàng bị chặn (409 `application.open_comments`) khi phiên bản hiện tại còn nhận xét OPEN. Sau khi Manager chuyển hồ sơ (TRANSFER) hoặc cán bộ trả lại rồi người khác nhận (RELEASE → CLAIM), các nhận xét OPEN của cán bộ trước vẫn còn. Cán bộ mới chỉ còn cách yêu cầu công dân bổ sung, kể cả khi đã kiểm tra và thấy lỗi đó không còn đúng. Nay cán bộ đang phụ trách được rút nhận xét đó, bắt buộc ghi lý do.

### POST `/api/v1/officer/applications/{id}/comments/{commentId}/withdraw`

- **Ai dùng:** Bearer FRONT_DESK_OFFICER có `workflow.comments.write`, không kiêm MANAGER, là **người đang phụ trách** hồ sơ, cùng phường, không phải người nộp. Manager không được rút thay.
- **Khi nào:** hồ sơ đang `UNDER_REVIEW`; nhận xét phải `OPEN` và thuộc **phiên bản hiện tại**. Rút được cả nhận xét do cán bộ trước hay do chính mình tạo nhầm.
- **Body:**

```json
{ "reason": "Đã đối chiếu bản gốc, họ tên khớp CCCD" }
```

Lý do trim, 5–500 ký tự.

- **Kết quả 200:** `ReviewResultDto` như POST comments. Nhận xét chuyển `status: "WITHDRAWN"`, giữ nguyên nội dung, người tạo và thời điểm tạo; thêm `withdrawnBy`, `withdrawnAt`, `withdrawReason`. Không đổi trạng thái hồ sơ, deadline hay người phụ trách. Không tạo thông báo.
- **Sau khi rút hết** nhận xét OPEN của phiên bản hiện tại, gọi lại `confirm-readiness`. Nếu vẫn còn lỗi thật thì để OPEN và dùng `request-revision` như cũ.
- **Lỗi:**
  - 400 `workflow.validation`: thiếu lý do hoặc lý do sai độ dài.
  - 403 `application.forbidden`: không phải cán bộ đang phụ trách, khác phường, là Manager, hoặc là người nộp.
  - 404 `application.not_found` / `application.comment_not_found`: hồ sơ không có, hoặc nhận xét không thuộc hồ sơ này.
  - 409 `application.invalid_status`: hồ sơ không ở UNDER_REVIEW.
  - 409 `application.comment_not_open`: nhận xét đã RESOLVED/WITHDRAWN hoặc thuộc phiên bản cũ. Tải lại danh sách nhận xét; không gọi lặp.

### Thay đổi ở API đọc nhận xét

- `CommentDto` (GET `/api/v1/applications/{id}/comments`, `associatedComments` của GET `/diff`) thêm ở cuối: `withdrawnBy`, `withdrawnAt`, `withdrawReason` (null nếu chưa rút). `status` có thêm giá trị `WITHDRAWN`; query `status=WITHDRAWN` hợp lệ.
- **Công dân chủ hồ sơ không thấy** nhận xét đã rút ở cả hai API (nhận xét đó chưa bao giờ thành yêu cầu bổ sung, lý do là nội bộ). Cán bộ/Manager trong phường vẫn thấy đủ kèm lý do.
- `request-revision` vẫn cần ít nhất một nhận xét OPEN; nhận xét đã rút không được tính. Nộp lại chỉ chuyển OPEN → RESOLVED, không đụng nhận xét WITHDRAWN.

### Triển khai

Chạy `docs/sql/workflow-comment-withdrawal.sql` (migration `20261029010912_CommentWithdrawal`) **sau** `workflow-applicant-name-activity.sql`, rồi deploy Workflow. Không cần route gateway mới (dùng `/api/v1/officer/applications/{**catch-all}`). Rollback migration bị chặn khi đã có nhận xét WITHDRAWN, để không mất dấu vết rút.


## Đính chính mã lỗi AIOCR khi DB bận/mất kết nối — 29/10/2026 (AIOCR-ERR-01)

Trước bản sửa này, hai trường hợp đã ghi trong hướng dẫn **không trả đúng mã**:

- Gửi tin thứ hai vào cùng phiên khi lượt trước chưa xong: tài liệu ghi 409 `chat.busy`, thực tế trả **502 `ai.invalid_response`**.
- Database AIOCR mất kết nối: tài liệu ghi 503 `chat.database_unavailable` / `knowledge.database_unavailable`, thực tế trả **502 `ai.invalid_response`**.

Nguyên nhân: EF Core bọc lỗi Postgres tạm thời (khóa dòng `55P03`, mất kết nối) trong `InvalidOperationException`, nên bộ xử lý lỗi xếp nhầm vào nhóm "AI trả dữ liệu sai". Nay trả đúng như mô tả ở trên. Không đổi route, body hay DTO.

FE nên xử lý:
- `409 chat.busy`: giữ nút gửi ở trạng thái chờ, gửi lại khi lượt trước trả về; không coi là lỗi AI.
- `503 chat.database_unavailable`: báo hệ thống bận, thử lại sau; không hiện "AI trả lời sai".


## Gỡ bỏ SMS khỏi hệ thống — 29/10/2026 (SMS-REMOVE-01)

**Lý do:** gửi SMS thật (eSMS, brandname) cần giấy phép kinh doanh; hệ thống chỉ dùng dịch vụ miễn phí. Mọi mục SMS ở trên (IAM OTP qua eSMS 22/10, xác minh số điện thoại 23/10, SMS thông báo hồ sơ 23/10, đối soát SMS 24/10) **không còn hiệu lực**.

### API đã gỡ (gọi sẽ nhận 404)

| API | Trước đây |
|---|---|
| GET `/api/v1/users/me/phone-verification` | Trạng thái xác minh số điện thoại |
| POST `/api/v1/users/me/phone-verification/request` | Gửi OTP SMS xác minh số |
| POST `/api/v1/users/me/phone-verification/confirm` | Xác nhận OTP SMS |
| POST `/api/v1/admin/notification-deliveries/{id}/sms-reconciliation` | Đối soát SMS với eSMS |

FE cần bỏ màn/nút xác minh số điện thoại và nút đối soát SMS nếu có.

### API thay đổi

- POST `/api/v1/auth/password-otp/request`: OTP **chỉ gửi qua Email**. `channel` có thể bỏ (mặc định `EMAIL`); gửi `"SMS"` → 400 lỗi validation "OTP chỉ gửi qua Email.". Message 202 chung đổi thành "...mã OTP sẽ được gửi qua Email...". Các phần khác (cooldown 60 giây, tối đa 10 OTP/24 giờ, 5 phút hết hạn, tối đa 5 lần thử) giữ nguyên. Bỏ hạn mức riêng 5 SMS/24 giờ.
- POST `/api/v1/admin/notification-deliveries/{id}/replay`: bỏ trường `acknowledgeSmsCost` (gửi kèm cũng bị bỏ qua). Delivery kênh SMS cũ không gửi lại được: 409 `notifications.channel_removed`.
- GET `/api/v1/admin/notification-deliveries`: vẫn lọc được `channel=SMS` để xem các dòng cũ.
- Thông báo hồ sơ chỉ còn kênh **IN_APP** (SignalR) và **EMAIL** (khi `Email:Enabled=true`). Inbox không tạo delivery SMS nữa; delivery SMS còn `Pending` từ trước được đóng thành `Suppressed` với `errorCode: "sms.removed"`, không gửi.

### Dữ liệu và cấu hình

- **Không xóa bảng/cột** trong DB: `users.verified_phone_number`, cột `external_message_id`, `provider`, `is_sandbox` của `notification_deliveries`, ràng buộc channel cho phép `SMS` vẫn giữ để đọc được dữ liệu cũ. Không cần migration.
- Số điện thoại vẫn là thông tin hồ sơ cá nhân bình thường (không xác minh). IAM không còn gửi số điện thoại sang Analytics trong API danh sách người nhận thông báo nội bộ.
- Bỏ khỏi cấu hình: mục `Sms` trong appsettings IAM và Analytics, `PasswordOtp:MaxSmsPer24Hours`, biến `Sms__*` và `NOTIFICATION_SMS_*` trong docker-compose và `.env.example`. Biến môi trường SMS còn đặt trên Azure không gây lỗi nhưng nên xóa.
- Tài liệu vận hành SMS đã gỡ khỏi repo ngày 09/11/2026.

## 18 API Điều phối hồ sơ, Lịch làm/Nghỉ phép và Tham vấn chuyên môn — 29/10/2026 (STAFFING-WORKFLOW-01)

### A. Nhóm ManagerDispatchController — Điều phối hồ sơ (/api/v1/manager/applications)

Manager cần quyền `workflow.dispatch.read`, thao tác ghi cần `workflow.dispatch.write`. Tất cả hồ sơ được lọc theo `WardCode` của Manager từ IAM access-context.

#### 1. Danh sách hồ sơ điều phối
- **Method & Route:** `GET /api/v1/manager/applications?page=1&pageSize=20&search=&sort=&status=`
- **Mục đích:** Manager xem toàn bộ hồ sơ trong phường (bao gồm chưa phân công và đã phân công) để điều phối. **Từ 25/11/2026 (DISPATCH-DRAFT-01):** không còn trả bản nháp (`DRAFT`) của công dân; `status=DRAFT` trả 400 `dispatch.invalid_query`. Các API chi tiết/ứng viên/lịch sử phân công cũng coi bản nháp là ngoài phạm vi (404).
- **Query params:** `page` (1–1000000), `pageSize` (1–100). **Từ 13/11/2026 (DISPATCH-SEARCH-01), đều tùy chọn:** `search` (≤ 200 ký tự) tìm không phân biệt hoa thường và dấu tiếng Việt (kể cả đ/Đ) trong mã hồ sơ, tên thủ tục và tên cán bộ phụ trách; nhiều từ cách nhau bởi khoảng trắng thì mọi từ đều phải khớp (tối đa 10 từ); ký tự `%`, `_` được tìm đúng chữ. `sort` = `createdAt_asc` (mặc định, cũ nhất trước như cũ) hoặc `createdAt_desc` (mới nhất trước); luôn kèm `id` cùng chiều nên ghép các trang không trùng, không thiếu. `status` = một trạng thái Workflow (`SUBMITTED`, `UNDER_REVIEW`, `NEED_REVISION`, `DOCUMENTS_READY`, `OFFICIALLY_RECEIVED`, `APPROVED`, `CANCELLED`, `REJECTED`; không phân biệt hoa thường; `DRAFT` bị bỏ từ 25/11/2026). Không truyền gì: kết quả giống hệt trước đây. `total` là số hồ sơ sau khi lọc. Ví dụ: `?page=1&pageSize=10&sort=createdAt_desc&search=khai%20tu&status=UNDER_REVIEW`.
- **Kết quả 200:** Object `{ items: DispatchApplication[], page, pageSize, total }`. Mỗi item gồm: `id, applicationCode, procedureId, procedureTitle, status, assignedOfficerId, assignedOfficerName, assignmentVersion, procedureCategoryId`. Tên cán bộ được lưu tại thời điểm phân công. Nếu ID trống, hiển thị “Chưa phân công”. Nếu có ID nhưng tên trống, hiển thị “Chưa có tên cán bộ”.
- **Lỗi & Khắc phục:** 400 `dispatch.invalid_page` (page/pageSize sai), 400 `dispatch.invalid_query` (search > 200 ký tự, sort hoặc status không hợp lệ — sửa tham số), 403 (không phải Manager có phường), 503 (IAM không khả dụng). Cần chạy `docs/sql/workflow-dispatch-search.sql` (bật extension `unaccent`, thêm index `(ward_code, created_at, id)`) trước khi deploy Workflow, nếu không tìm kiếm trả lỗi 500.

#### 2. Danh sách cán bộ phù hợp để phân công
- **Method & Route:** `GET /api/v1/manager/applications/{id}/assignment-candidates`
- **Mục đích:** Lấy danh sách cán bộ một cửa trong phường kèm trạng thái đủ điều kiện (`eligible`) và lý do chặn (`blockingReasons`).
- **Kiểm tra nghiệp vụ:** Cán bộ hoạt động, đúng phường, vai trò `FRONT_DESK_OFFICER`, đúng lĩnh vực (`categoryId`), có quyền `workflow.assign`, không phải người nộp, có ca làm hiện tại và không có nghỉ phép đã duyệt.
- **Chế độ thử nghiệm:** Nếu cấu hình `Staffing:SkipShiftCheck=true` (hoặc biến môi trường `Staffing__SkipShiftCheck=true`), response trả thêm header `X-Staffing-Shift-Check: skipped` và loại bỏ kiểm tra ca làm hiện tại (`NO_ACTIVE_SHIFT`). Điều kiện nghỉ phép đã duyệt (`APPROVED_LEAVE`) vẫn giữ nguyên. Header được expose qua CORS.
- **Kết quả 200:** Mảng `DispatchCandidate[]`: `{ officerId, fullName, eligible, activeApplicationCount, blockingReasons }`.
- **Lỗi & Khắc phục:** 404 (hồ sơ ngoài phạm vi), 503 (Catalog/IAM không khả dụng).

#### 3. Giao hoặc chuyển cán bộ thụ lý
- **Method & Route:** `POST /api/v1/manager/applications/{id}/assignments`
- **Body:** `{ officerId: Guid, expectedAssignmentVersion: long, reason: string }`.
- **Mục đích:** Manager giao hồ sơ mới nộp hoặc chuyển giao hồ sơ sang cán bộ khác.
- **Kiểm tra nghiệp vụ:** Hồ sơ ở trạng thái `SUBMITTED`, `UNDER_REVIEW`, `NEED_REVISION`, `DOCUMENTS_READY`; snapshot nộp tồn tại; `expectedAssignmentVersion` khớp version hiện tại; cán bộ đích thỏa mãn toàn bộ điều kiện như API 2. Transaction sử dụng advisory lock theo phường và `SELECT FOR UPDATE` trên hồ sơ. Lưu lịch sử vào bảng chuẩn `application_assignment_history` và cập nhật `AssignmentVersion`.
- **Kết quả 200:** `AssignmentRecord` `{ id, applicationId, fromOfficerId, toOfficerId, actorId, version, reason, createdAt, action }`.
- **Lỗi & Khắc phục:** 400 (dữ liệu sai), 404 (không tìm thấy), 409 (xung đột version hoặc trạng thái không hợp lệ), 422 (cán bộ không đủ điều kiện/đang nghỉ/không có ca), 503 (lỗi IAM/Catalog).

#### 4. Lịch sử phân công của hồ sơ
- **Method & Route:** `GET /api/v1/manager/applications/{id}/assignments`
- **Mục đích:** Xem toàn bộ lịch sử phân công/chuyển giao của hồ sơ theo thứ tự tăng dần.
- **Kết quả 200:** Mảng `AssignmentRecord[]`.

---

### B. Nhóm StaffingController — Lịch làm và Nghỉ phép (/api/v1/staffing)

Quyền đọc chung: `workflow.staffing.read`. Quyền quản lý: `workflow.staffing.manage`. Quyền xin nghỉ: `workflow.leave.request`.

#### 5. Danh sách ca làm việc
- **Method & Route:** `GET /api/v1/staffing/shifts?from={ISO8601}&to={ISO8601}`
- **Mục đích:** Xem lịch ca làm việc trong khoảng thời gian (tối đa 93 ngày). Manager xem toàn phường; cán bộ chỉ xem ca của mình.
- **Kết quả 200:** Mảng `OfficerShift[]` `{ id, officerId, wardCode, startsAtUtc, endsAtUtc, createdBy, createdAtUtc, cancelledBy, cancelledAtUtc, cancellationReason }`.

#### 6. Xem toàn bộ lịch ca làm của cán bộ theo tháng (Manager)
- **Method & Route:** `GET /api/v1/staffing/ward-shifts?year={năm}&month={tháng}`
- **Ai dùng:** Manager có `workflow.staffing.manage`. Cán bộ thường không có quyền này.
- **Khi nào dùng:** FE hiển thị bảng lịch tháng (calendar view) cho toàn phường — Manager muốn xem tất cả ca của từng cán bộ trong tháng, kể cả ca đã hủy.
- **Params:** `year` từ 2000–2100; `month` từ 1–12 (theo UTC).
- **Kết quả 200:** Mảng `WardShiftView[]` — mỗi phần tử là một cán bộ có ca trong tháng:
  ```json
  [
    {
      "officerId": "uuid",
      "shifts": [
        { "id": "uuid", "officerId": "uuid", "wardCode": "...", "startsAtUtc": "...", "endsAtUtc": "...",
          "createdBy": "uuid", "createdAtUtc": "...", "cancelledBy": null, "cancelledAtUtc": null, "cancellationReason": null }
      ]
    }
  ]
  ```
- **Lỗi thường gặp:**
  - `403 staffing.forbidden` — không phải Manager hoặc thiếu `workflow.staffing.manage`.
  - `400 staffing.invalid_month` — `year` hoặc `month` ngoài giới hạn.
- **Lưu ý:** Ca nằm một phần trong tháng (bắt đầu trước cuối tháng và kết thúc sau đầu tháng) đều được trả về. Kết quả sắp xếp theo `officerId` rồi theo `startsAtUtc`.

#### 7. Tạo ca làm việc mới
- **Method & Route:** `POST /api/v1/staffing/shifts`
- **Ai dùng:** Manager có `workflow.staffing.manage`.
- **Body:** `{ officerId: Guid, startsAt: ISO8601, endsAt: ISO8601 }`.
- **Kiểm tra nghiệp vụ:** Thời gian bắt đầu ở tương lai; thời lượng ca từ 1 phút đến 24 giờ; không rơi vào ngày đóng cửa/lễ trừ khi gửi `allowClosure: true` (`409 staffing.closure`, từ 16/12/2026); tổng thời lượng các ca hoạt động của cán bộ trong ngày bắt đầu (giờ Việt Nam `UTC+07:00`) **không quá 8 giờ** (từ 16/12/2026; ca vắt qua nửa đêm chia theo ngày lịch; `400 staffing.daily_hours_exceeded`) và tổng giờ làm trong tuần Thứ Hai–Chủ Nhật không vượt quá **48 giờ** (`400 staffing.weekly_hours_exceeded`); không trùng ca làm việc khác hoặc khoảng nghỉ đã duyệt của cùng cán bộ (`409 staffing.overlap`); cán bộ thuộc phường quản lý (`422 staffing.officer_ineligible`).
- **Kết quả 200:** `OfficerShift` đã tạo.

#### 7. Hủy ca làm việc
- **Method & Route:** `POST /api/v1/staffing/shifts/{id}/cancel`
- **Ai dùng:** Manager có `workflow.staffing.manage`.
- **Body:** `{ reason: string }` (1–2000 ký tự).
- **Kết quả 200:** `OfficerShift` đã cập nhật `cancelledBy, cancelledAtUtc, cancellationReason`.

#### 8. Danh sách yêu cầu nghỉ phép
- **Method & Route:** `GET /api/v1/staffing/leaves?from={ISO8601}&to={ISO8601}`
- **Mục đích:** Xem danh sách yêu cầu nghỉ phép trong khoảng thời gian (tối đa 93 ngày). Manager xem của toàn phường; cán bộ chỉ xem của mình.
- **Kết quả 200:** Mảng `OfficerLeave[]` `{ id, officerId, wardCode, startsAtUtc, endsAtUtc, reason, status, version, createdAtUtc, decidedBy, decidedAtUtc, decisionReason }`.

#### 9. Gửi yêu cầu nghỉ phép
- **Method & Route:** `POST /api/v1/staffing/leaves`
- **Ai dùng:** Cán bộ có `workflow.leave.request` (lấy danh tính từ token).
- **Body:** `{ startsAt: ISO8601, endsAt: ISO8601, reason: string }`.
- **Kiểm tra nghiệp vụ:** Giờ bắt đầu không ở quá khứ (sai số 1 phút, `400 staffing.start_in_past`, từ 16/12/2026); khoảng thời gian dương và tối đa 93 ngày; **khoảng xin nghỉ phải giao với ít nhất một ca làm còn hiệu lực của chính cán bộ** (sửa 16/12/2026: trước đây mọi ngày phải có ca; nay ngày lễ/không ca ở giữa được bỏ qua) (nếu thiếu trả `400 staffing.no_scheduled_shift`, không cho chọn ngày chưa có lịch); không trùng khoảng nghỉ `PENDING` hoặc `APPROVED` đã có. Trạng thái khởi tạo: `PENDING`, version = 0.
- **Kết quả 200:** `OfficerLeave` vừa tạo.

#### 10. Quyết định phê duyệt / từ chối / hủy yêu cầu nghỉ phép
- **Method & Route:** `POST /api/v1/staffing/leaves/{id}/decision`
- **Body:** `{ expectedVersion: int, decision: "APPROVED" | "REJECTED" | "CANCELLED", reason: string }`.
- **Kiểm tra nghiệp vụ:** Cán bộ chỉ được hủy (`CANCELLED`) yêu cầu `PENDING` của chính mình (không được tự duyệt/từ chối). Manager được duyệt/từ chối yêu cầu `PENDING`, hoặc hủy yêu cầu `APPROVED` khi cán bộ quay lại làm sớm. Kiểm tra `expectedVersion` chống ghi đè đồng thời.
- **Kết quả 200:** `OfficerLeave` cập nhật.

#### 11. Xem hồ sơ bị ảnh hưởng khi cán bộ nghỉ
- **Method & Route:** `GET /api/v1/staffing/leaves/{id}/impact`
- **Ai dùng:** Manager có `workflow.staffing.manage`.
- **Mục đích:** Liệt kê các hồ sơ đang được giao cho cán bộ xin nghỉ ở các trạng thái đang xử lý (`SUBMITTED`, `UNDER_REVIEW`, `NEED_REVISION`, `DOCUMENTS_READY`) để Manager phân công bàn giao trước khi duyệt.
- **Kết quả 200:** Mảng `DispatchApplication[]`.

#### 12. Lịch sử quyết định nghỉ phép
- **Method & Route:** `GET /api/v1/staffing/leaves/{id}/history`
- **Mục đích:** Xem các bước phê duyệt/thay đổi trạng thái của yêu cầu nghỉ phép.
- **Kết quả 200:** Mảng `OfficerLeaveDecision[]` `{ id, leaveId, actorId, version, fromStatus, toStatus, reason, createdAtUtc }`.

#### 12b. Thống kê lịch nghỉ của cán bộ theo tháng và theo năm
- **Method & Route:** `GET /api/v1/staffing/leaves/statistics?year={2000..2100}&month={1..12}&officerId={uuid}`
- **Ai dùng:** Cả Manager và Cán bộ (`workflow.staffing.read`).
  - **Cán bộ:** chỉ xem thống kê của chính mình; nếu truyền `officerId` khác mình trả `403 staffing.forbidden`.
  - **Manager:** mặc định xem tổng hợp toàn phường và từng cán bộ trong phường (bao gồm cả cán bộ chưa phát sinh nghỉ); có thể truyền `officerId` để lọc 1 cán bộ thuộc phường (`404 staffing.not_found` nếu không thuộc phường).
- **Cách dùng & tham số:**
  - `year` (bắt buộc, `2000–2100`).
  - `month` (tùy chọn, `1–12`): truyền vào để xem thống kê theo tháng; bỏ trống để xem thống kê cả năm kèm chi tiết 12 tháng (`monthlyBreakdown`).
- **Kết quả 200:** `LeaveStatisticsView` `{ year, month, wardCode, totals, byOfficer, monthlyBreakdown }` với số đơn theo từng trạng thái (`totalRequests`, `approvedRequests`, `pendingRequests`, `rejectedRequests`, `cancelledRequests`), `approvedDays` (số ngày có phép `APPROVED` theo `UTC+07:00`, không đếm trùng khi nhiều ca nghỉ cùng ngày) và `approvedHours` (cắt đúng phần thời gian giao với tháng/năm).
- **Lỗi thường gặp:** `400 staffing.invalid_period`, `403 staffing.forbidden`, `404 staffing.not_found`, `503 staffing.iam_unavailable`.

---

### C. Nhóm ConsultationsController — Tham vấn chuyên môn (/api/v1/staffing/consultations & /api/v1/applications/{id}/consultations)

Quyền đọc: `workflow.consultation.read`. Quyền tạo/đóng: Manager có `workflow.dispatch.write`. Quyền trả lời: chuyên viên có `workflow.consultation.respond`.

#### 13. Hộp thư tham vấn
- **Method & Route:** `GET /api/v1/staffing/consultations?page=1&pageSize=20`
- **Mục đích:** Manager xem toàn bộ tham vấn trong phường; chuyên viên xem các tham vấn được giao cho mình.
- **Kết quả 200:** `{ items: ApplicationConsultation[], page, pageSize, total }`.

#### 14. Danh sách tham vấn của hồ sơ cụ thể
- **Method & Route:** `GET /api/v1/applications/{id}/consultations`
- **Mục đích:** Xem các tham vấn của hồ sơ. Cán bộ thụ lý chính và Manager xem được toàn bộ; chuyên viên chỉ xem tham vấn của mình.
- **Kết quả 200:** Mảng `ApplicationConsultation[]`.

#### 15. Tạo yêu cầu tham vấn
- **Method & Route:** `POST /api/v1/applications/{id}/consultations`
- **Ai dùng:** Manager có `workflow.dispatch.write`.
- **Body:** `{ specialistId: Guid, expectedAssignmentVersion: long, question: string }`.
- **Kiểm tra nghiệp vụ:** Hồ sơ ở trạng thái `UNDER_REVIEW`, có cán bộ thụ lý chính; `specialistId` phải là cán bộ khác người thụ lý chính và khác người nộp, hoạt động, cùng phường, phụ trách cùng lĩnh vực (`categoryId`), có quyền `workflow.consultation.respond`, có ca làm việc và không trong thời gian nghỉ; `expectedAssignmentVersion` khớp. Cho phép tạo nhiều phiếu tham vấn (đồng thời hoặc nối tiếp) cho cùng một chuyên viên trên cùng một hồ sơ ngay cả khi phiếu trước chưa đóng (`OPEN`/`ANSWERED`).
- **Kết quả 200:** `ApplicationConsultation` `{ id, applicationId, specialistId, requestedBy, applicationVersion, assignmentVersion, question, status: "OPEN", version: 0, createdAtUtc }`.

#### 16. Trả lời tham vấn
- **Method & Route:** `POST /api/v1/applications/{id}/consultations/{consultationId}/answer`
- **Ai dùng:** Chuyên viên được chỉ định (`specialistId == actor.Id`), có quyền `workflow.consultation.respond`.
- **Body:** `{ expectedVersion: int, text: string }`.
- **Kiểm tra nghiệp vụ:** Tham vấn đang `OPEN`; hồ sơ vẫn đang `UNDER_REVIEW` với đúng phiên bản nộp và phiên bản phân công như lúc tạo tham vấn (nếu hồ sơ đã chuyển cán bộ khác hoặc nộp lại bản mới, tham vấn trở nên lỗi thời).
- **Kết quả 200:** `ApplicationConsultation` chuyển trạng thái `ANSWERED`.

#### 17. Đóng tham vấn
- **Method & Route:** `POST /api/v1/applications/{id}/consultations/{consultationId}/close`
- **Ai dùng:** Manager có `workflow.dispatch.write`.
- **Body:** `{ expectedVersion: int, text: string }`.
- **Kết quả 200:** `ApplicationConsultation` chuyển trạng thái `CLOSED`, ghi nhận `closedBy, closedAtUtc, closeReason`.

#### 18. Xác thực quyền đọc tài liệu tham vấn
- **Method & Route:** `GET /api/v1/applications/{id}/consultations/document-access`
- **Ai dùng:** Chuyên viên có `workflow.consultation.respond` để hệ thống `DocumentForm` xác thực quyền đọc hồ sơ, giấy tờ đính kèm và tải tờ khai DOCX (`GET /api/v1/officer/submissions/{submissionId}/download-docx`, `GET /api/v1/applications/{id}/file-versions`) ở chế độ chỉ đọc khi tham vấn.
- **Kiểm tra nghiệp vụ:** Tồn tại tham vấn chưa đóng (`status != 'CLOSED'`), đúng chuyên viên, đúng version phân công và phiên bản hồ sơ.
- **Kết quả 200:** `{ allowed: true, applicationId, version }`.

## Cache quyền truy cập (access-context) — 30/10/2026 (ACCESS-CACHE-01)

**Không đổi API, request hay response.** Chỉ đổi cách các service hỏi IAM phía sau.

- Trước đây mỗi request có token tới Workflow, DocumentForm, ProcedureCatalog, Analytics, AIOCR đều gọi IAM `GET /api/v1/users/access-context`; riêng Workflow gọi 2 lần mỗi request. Nay kết quả thành công được nhớ 30 giây (mặc định) theo từng token, nên trong 30 giây đó request sau không hỏi lại IAM.
- **FE cần biết:** sau khi người dùng đổi mật khẩu, bị khóa, bị thu hồi phiên hoặc admin đổi vai trò/quyền/phường, các service ngoài IAM có thể vẫn nhận token cũ hoặc quyền cũ tối đa khoảng 30 giây (SignalR có thể tới ~45 giây). Sau đó trả 401 `auth.session_revoked` như trước. Khi test đổi quyền, chờ ~30 giây hoặc đăng nhập lại để lấy token mới (token mới có mục cache mới).
- Mã lỗi không đổi: 401 `auth.session_revoked`, 503 `auth.session_unavailable` / `application.iam_unavailable` / `knowledge.iam_unavailable`. Lỗi không được cache.
- Cấu hình: `Iam__AccessContextCacheSeconds` (0–60, mặc định 30; đặt 0 để tắt và quay về hỏi IAM mỗi request). Không cần Redis hay dịch vụ trả phí.

## Giới hạn và nhật ký lượt gọi AI — 30/10/2026 (AI-USAGE-01)

**Mục đích:** giữ Gemini trong hạn mức miễn phí và biết AI đã được dùng bao nhiêu. Mỗi lần AIOCR gọi Gemini (chat, chat có nguồn, đọc CCCD, tiền kiểm giấy tờ, embedding) được ghi một dòng vào bảng `ai_request_logs`: ai gọi, loại thao tác, model, thành công hay lỗi, số token, thời gian. **Không lưu câu hỏi, câu trả lời, file hay số CCCD.**

### Hạn mức mỗi ngày (theo ngày giờ Việt Nam)

- Mỗi người: tối đa `Assistant:DailyRequestsPerUser` lượt (mặc định **30**), tính chung chat, đọc CCCD và tiền kiểm giấy tờ.
- Toàn hệ thống: tối đa `Assistant:DailyRequestsTotal` lượt (mặc định **500**).
- Đặt 0 để bỏ giới hạn tương ứng. Embedding không bị tính vào hạn mức (chỉ ghi log).
- Câu hỏi RAG không có nguồn phù hợp (trả câu cố định, không gọi Gemini) không tốn lượt.
- Vượt hạn mức → **429**, ProblemDetails `code`:
  - `ai.quota_exceeded`: người dùng đã hết lượt hôm nay. FE hiện thông báo và cho thử lại ngày mai.
  - `ai.daily_limit_reached`: cả hệ thống hết lượt hôm nay.
  - Khác với 429 của giới hạn tốc độ (10 request/phút/người, không có `code`): chờ 1 phút rồi thử lại.
- Độ dài câu trả lời: `Gemini:MaxOutputTokens` (mặc định 4096, giới hạn 256–8192). Câu trả lời bị cắt → **502** `ai.output_truncated` (trước đây là `ai.invalid_response`); FE gợi ý người dùng hỏi ngắn hơn.

### GET `/api/v1/ai/knowledge/usage?from=YYYY-MM-DD&to=YYYY-MM-DD`

- **Ai dùng:** PROCEDURE_MANAGER hoặc IT_ADMIN có quyền `knowledge.manage` (giống các API Knowledge Base).
- **Khi nào:** xem AI đã dùng bao nhiêu, còn bao nhiêu lượt hôm nay, có lỗi nhiều không.
- `from`/`to` là ngày giờ Việt Nam, mặc định 7 ngày gần nhất, tối đa 93 ngày.
- **200:** `{ from, to, dailyRequestsPerUser, dailyRequestsTotal, maxOutputTokens, usedToday, days: [{ date, operation, success, failed, rejected, promptTokens, outputTokens, totalTokens }] }`. `operation`: CHAT, CHAT_RAG, CCCD_EXTRACT, DOCUMENT_VERIFY, EMBED_QUERY, EMBED_DOCUMENTS. `usedToday` là số lượt đã tính vào hạn mức toàn hệ thống hôm nay.
- **Lỗi:** 400 `ai.invalid_range` (to < from hoặc quá 93 ngày); 401; 403 `knowledge.forbidden`; 503 `chat.not_configured` (chưa có DB AIOCR).
- **Gateway:** dùng route `/api/v1/ai/knowledge/**` có sẵn, không cần route mới.

**Triển khai:** chạy `docs/sql/aiocr-ai-request-logs.sql` trên DB AIOCR (`wardmate-db`) trước khi deploy AIOCR, hoặc để `Database__AutoMigrate=true`. Biến môi trường tùy chọn: `Assistant__DailyRequestsPerUser`, `Assistant__DailyRequestsTotal`, `Gemini__MaxOutputTokens`.

## Kiểm tra sức khỏe service — 30/10/2026 (HEALTH-01)

Mỗi service IAM, ProcedureCatalog, ApplicationWorkflow, DocumentForm, AnalyticsSystem, AIOCR có 2 đường dẫn, không cần đăng nhập:

| Đường dẫn | Ý nghĩa | Dùng cho |
|---|---|---|
| `GET /health` | Tiến trình còn chạy. **Không** kiểm tra DB hay RabbitMQ, luôn 200 `Healthy` khi app sống | Liveness probe Azure/Docker (giữ như cũ) |
| `GET /health/ready` | Kiểm tra DB và RabbitMQ. 200 khi ổn (Healthy hoặc Degraded), **503** khi có phần Unhealthy | Người vận hành, readiness probe, kiểm tra sau deploy |

Ví dụ `/health/ready`:

```json
{ "status": "Healthy", "durationMs": 31, "checks": [
  { "name": "database", "status": "Healthy", "description": "reachable", "durationMs": 29 },
  { "name": "rabbitmq", "status": "Healthy", "description": "connected", "durationMs": 0 } ] }
```

- **database:** mở kết nối tới DB của service (tối đa 5 giây). Analytics có `notifications-database` và `analytics-database`. AIOCR chỉ kiểm tra khi có `ConnectionStrings__AiOcrDatabase`.
- **rabbitmq** (Workflow, Analytics): đọc trạng thái kết nối của worker, **không mở kết nối mới**. `disabled` (Healthy) khi `RabbitMq__Enabled=false`; `connected`; `connecting` (Degraded, vài giây sau khi khởi động); `disconnected` (Unhealthy). Worker tự kết nối lại khi broker trở lại.
- `description` chỉ là chữ cố định hoặc tên loại lỗi, không chứa host, mật khẩu hay connection string.
- **Lưu ý:** gọi `/health/ready` cũng đánh thức app đang `minReplicas=0`. **Không** đặt `/health/ready` làm liveness probe: DB hoặc broker lỗi sẽ khiến Azure khởi động lại container liên tục.
- Gateway chưa có route tới `/health/ready` của từng service; gọi thẳng URL của service hoặc qua console Azure.

## Chatbot công khai cho người dân — 30/10/2026 (AI-GUEST-01)

**Mục đích:** người dân hỏi chatbot mà **không cần đăng nhập**. Chỉ `POST /api/v1/ai/chat/completions` được mở; đọc CCCD, tiền kiểm giấy tờ, danh sách phiên và lịch sử chat vẫn yêu cầu đăng nhập (401 khi thiếu token).

### POST `/api/v1/ai/chat/completions` (không cần token)

- Body giữ nguyên: `{ "message": "...", "conversationId": null, "wardCode": "WARD_001" }`. Response giữ nguyên: `{ conversationId, answer, relatedProcedures, citations, grounded }`.
- **Có token hợp lệ:** chạy như cũ, phiên gắn với tài khoản, xem lại được qua `GET /api/v1/ai/chat/sessions`.
- **Không có token (khách):** phiên thuộc "khách". Muốn hỏi tiếp, FE gửi lại `conversationId` vừa nhận. Khách **không** có API lịch sử: FE tự giữ các tin nhắn trên màn hình (ví dụ trong sessionStorage). Mất `conversationId` thì bắt đầu phiên mới.
- **Token hết hạn hoặc sai** trên API này không trả 401 mà được coi là khách. FE nên refresh token trước khi chat nếu muốn lưu vào lịch sử tài khoản.
- Khách không dùng được phiên của tài khoản và ngược lại: 404 `chat.not_found`.

### Hạn mức cho khách

| Giới hạn | Cấu hình (biến môi trường) | Mặc định | Vượt |
|---|---|---|---|
| Lượt/phút mỗi IP | `Assistant__GuestRequestsPerMinute` (1–60) | 5 | 429 không có `code`, chờ 1 phút |
| Lượt/ngày mỗi IP | `Assistant__DailyGuestRequestsPerIp` (0 = tắt) | 10 | 429 `ai.guest_quota_exceeded` |
| Lượt/ngày của tất cả khách | `Assistant__DailyGuestRequestsTotal` (0 = tắt) | 200 | 429 `ai.guest_limit_reached` |

- Lượt của khách vẫn tính vào hạn mức toàn hệ thống `Assistant__DailyRequestsTotal` (500). Phần khách tối đa 200, nên người đã đăng nhập luôn còn ít nhất 300 lượt.
- FE khi nhận `ai.guest_quota_exceeded` / `ai.guest_limit_reached`: hiện thông báo và nút **Đăng nhập để hỏi tiếp**.
- `GET /api/v1/ai/knowledge/usage` có thêm `dailyGuestRequestsTotal`, `dailyGuestRequestsPerIp`, `guestUsedToday`.

**Triển khai:** deploy lại AIOCR **và Gateway**. Gateway giờ đọc IP thật của người dùng từ ingress và chuyển xuống AIOCR. Nếu chỉ deploy AIOCR thì mọi khách có chung một IP (IP của gateway) và cùng chia 5 lượt/phút. Không cần migration hay SQL mới.

## WF-STAFFING-DI-01 — Khắc phục 500 khi khởi tạo controller (2026-11-01)
Áp dụng cho 18 API ManagerDispatch, Staffing và Consultations. Nếu log ghi `Unable to resolve service ... IDispatchService` (hoặc IStaffingService/IConsultationService), backend chưa đăng ký đủ dependency; request chưa tới nghiệp vụ/database. Cần phát hành bản có đăng ký scoped ba service và typed HTTP client IDispatchDirectory. FE giữ nguyên route, body, query và token hiện tại; không đổi dữ liệu hồ sơ để xử lý lỗi này. Sau triển khai phải gọi lại bằng tài khoản đúng quyền; bản sửa DI không xác nhận database hoặc mọi luồng nghiệp vụ đã đạt.

## DEADLINE-CLOSURE-01 — Ngày nghỉ phường và ngày lễ toàn quốc (2026-11-01)

Controller mới: `CalendarClosuresController` trong ApplicationWorkflow.API. Giữ nguyên 18 API staffing/dispatch/consultation. Prefix bên dưới là route API; Gateway đã chuyển `/api/v1/staffing/**` vào Workflow.

| API | Ai gọi và lúc nào | Dữ liệu gửi | Kết quả thành công |
|---|---|---|---|
| `GET /api/v1/staffing/closures?from=2026-11-01&to=2026-12-31` | MANAGER/FRONT_DESK_OFFICER có `workflow.staffing.read` xem lịch phường; IT_ADMIN có `workflow.calendar.manage` xem lịch toàn quốc | Hai ngày `yyyy-MM-dd`, gồm cả hai đầu, tối đa 400 ngày | 200, mảng ClosureDto. Manager/officer thấy toàn quốc và phường của mình; IT_ADMIN chỉ thấy toàn quốc. Có cả dòng đã hủy. |
| GET /api/v1/staffing/closures/yearly?year=2027&wardCode=...&includeCancelled=false | `IT_ADMIN`, `MANAGER`, `FRONT_DESK_OFFICER` **và `REGISTERED_CITIZEN`** (lấy toàn bộ ngày nghỉ trong năm dương lịch) | `year` (`2000..2100`); `wardCode` (tùy chọn, dùng cho công dân lọc thêm ngày nghỉ riêng của một phường); `includeCancelled` (chỉ có tác dụng với IT_ADMIN/MANAGER/FDO) | 200, `YearlyClosureView {year, wardCode, totalActive, nationalCount, wardCount, items}`. Công dân mặc định thấy ngày lễ quốc gia còn hiệu lực (hoặc cộng thêm ngày nghỉ phường nếu truyền `wardCode`), không lộ dòng đã hủy. |
| `GET /api/v1/staffing/closures/today?notifyInApp=true` | `MANAGER` và `FRONT_DESK_OFFICER` (`workflow.staffing.read`) gọi khi đăng nhập để kiểm tra & nhận thông báo ngày nghỉ hôm nay | `notifyInApp` (tùy chọn, mặc định `true`) | 200, `TodayHolidayNotice {date, isHoliday, notificationQueued, message, closures[]}`. Nếu hôm nay (`UTC+07:00`) là ngày nghỉ và `notifyInApp=true`, tự phát tối đa 1 thông báo In-App/SignalR (`HOLIDAY_TODAY`) trong ngày cho chính tài khoản đang đăng nhập (`notificationQueued=true`). |
| `GET /api/v1/staffing/closures/national/yearly/preview?year=2027&includeSubstituteDays=true&nationalDayAdjacentBefore=false` | IT_ADMIN có `workflow.calendar.manage` xem trước danh sách ngày lễ Việt Nam cả năm trước khi áp dụng | `year` (`2000..2100`), `includeSubstituteDays` (nghỉ bù khi rơi T7/CN, mặc định `true`), `nationalDayAdjacentBefore` (`true` chọn `01/09`, `false` chọn `03/09`) | 200, `NationalYearPreview {year, newCount, existingCount, pastCount, items[]}`. Đánh dấu rõ ngày nào đã tồn tại (`alreadyExists`), lý do hiện có (`existingReason`), ngày đã qua (`isPast`). |
| `POST /api/v1/staffing/closures/national/yearly` | IT_ADMIN có `workflow.calendar.manage` đồng bộ/khởi tạo lịch nghỉ toàn quốc cả năm một lần | `{"year":2027,"useVietnamPreset":true,"includeSubstituteDays":true,"nationalDayAdjacentBefore":false,"overrides":[{"date":"2027-02-05","reason":"..."}]}` | 200, `NationalYearSyncResult {year, addedCount, skippedExistingCount, skippedPastCount, rescheduledApplications, addedClosures}`. **Giữ nguyên** các ngày đã có (kể cả ngày thêm tay qua `/national`), chỉ thêm ngày tương lai còn thiếu và tính lại hạn xử lý 1 lượt. |
| `POST /api/v1/staffing/closures` | MANAGER có `workflow.staffing.manage` khai báo đóng cửa phường | `{"date":"2026-11-20","reason":"Quầy tạm đóng để bảo trì"}` | 200, `{closure, rescheduledApplications}`. Phường lấy từ IAM, không gửi wardCode. |
| `POST /api/v1/staffing/closures/national` | IT_ADMIN có `workflow.calendar.manage` bổ sung **1 ngày nghỉ đơn lẻ phát sinh** (luật mới/quyết định đột xuất) | Cùng body như trên | 200, `{closure, rescheduledApplications}`, `closure.wardCode = null`. |
| `POST /api/v1/staffing/closures/{id}/cancel` | MANAGER hủy dòng phường mình; IT_ADMIN hủy dòng toàn quốc | `{"reason":"Quầy hoạt động theo lịch bình thường"}` | 200, closure được đánh dấu hủy; số hồ sơ có hạn thay đổi trả trong `rescheduledApplications`. Chỉ hủy ngày sau hôm nay. |

`ClosureDto`: `id`, `wardCode`, `date`, `effectiveFromUtc`, `reason`, `createdBy`, `createdAtUtc`, `cancelled`, `cancelledBy`, `cancelledAtUtc`, `cancellationReason`. Ngày `date` dùng UTC+07, các timestamp dùng UTC. FE dùng `cancelled` để hiển thị trạng thái; sau tạo/hủy tải lại GET. Số `rescheduledApplications` chỉ đếm hồ sơ đổi hạn, không phải tổng số hồ sơ của phường. Giá trị 0 vẫn là thành công.

Lỗi và cách xử lý:
- 400 `staffing.invalid_date`: thiếu khoảng ngày, quá 400 ngày, ngày tạo đã qua hoặc vượt hôm nay + 366 ngày. Chọn lại ngày. Ngày/UUID/JSON sai định dạng có thể bị framework trả 400 `validation.failed` hoặc route không khớp trả 404.
- 400 `staffing.reason_required`: lý do rỗng hoặc quá 500 ký tự sau trim. Điền lại lý do. Thiếu trường bắt buộc có thể trả `validation.failed`.
- 401: đăng nhập/token không hợp lệ. 403: role/permission không đủ hoặc thao tác ngoài phường. Lỗi policy có thể không có ProblemDetails; lỗi service có `code=staffing.forbidden`.
- 404 `staffing.not_found`: ID closure không tồn tại.
- 409 `staffing.closure_exists`: đã có dòng hiệu lực cùng ngày trong cùng phạm vi. Tải lại lịch, dùng dòng có sẵn.
- 409 `staffing.closure_started`: ngày đã bắt đầu, không được hủy. `staffing.closure_cancelled`: dòng đã hủy, tải lại lịch.
- 503 `auth.session_unavailable` hoặc `application.iam_unavailable`: không xác minh được phiên/quyền với IAM. Kiểm tra IAM/BaseUrl; không đổi role hay bỏ xác thực để vượt lỗi.

Token phải do IAM cấp. Quyền mới cần migration IAM `20261101060000_WorkflowCalendarPermission`; Workflow cần migration `20261101055515_CalendarClosures` trước khi gọi API. Migration thuộc hai database khác nhau. SQL hỗ trợ nằm tại `docs/sql/workflow-calendar-closures.sql` và `docs/sql/iam-calendar-permission.sql`, có kiểm tra database đích; không chạy nhầm DB hoặc tự đánh dấu migration khi schema chưa đúng.

Đây là lịch điều chỉnh hạn tiền kiểm nội bộ. Không tự chặn tạo ca, claim/phân công hay chuyển cán bộ; riêng `GET /closures/today` phát tối đa 1 thông báo In-App/ngày cho Manager/Officer khi đăng nhập vào ngày nghỉ. Lịch nghỉ riêng của một cán bộ vẫn dùng `staffing/leaves` hoặc `shift-change-requests`.

## Quản lý hạn mức ngày nghỉ phép 2 cấp & Quy tắc 0.5 / 1 ngày nghỉ (`LEAVE-QUOTA-1211`, 11/12/2026)

| API | Ai gọi | Dữ liệu gửi | Kết quả 200 & Ghi chú |
|---|---|---|---|
| `GET /api/v1/staffing/leave-quotas/global?year=2026` | `IT_ADMIN` (`workflow.calendar.manage`) | `year` (`2000..2100`) | `LeaveQuotaPolicyView` trần toàn hệ thống năm đó, hoặc `null` nếu chưa đặt. |
| `PUT /api/v1/staffing/leave-quotas/global` | `IT_ADMIN` (`workflow.calendar.manage`) | `{"year":2026,"maxMonthlyDays":3.0,"maxYearlyDays":12.0}` | Đặt trần tối đa theo tháng (`0..31`) và theo năm (`0..366`, bội số `0.5`, `maxMonthlyDays <= maxYearlyDays`). |
| `GET /api/v1/staffing/leave-quotas/ward?year=2026&month=12` | `MANAGER` (`workflow.staffing.manage`) | `year` (`2000..2100`), tùy chọn `month` (`1..12`) | `WardLeaveQuotaOverview` gồm `globalPolicy`, `wardPolicy`, `effectiveMonthlyDays`, `effectiveYearlyDays` và danh sách `officers` (đã duyệt, đang chờ, còn lại tháng & năm). |
| `PUT /api/v1/staffing/leave-quotas/ward` | `MANAGER` (`workflow.staffing.manage`) | `{"year":2026,"monthlyDays":2.5,"yearlyDays":10.0}` | Đặt hạn mức cho phường mình theo năm; không vượt trần IT Admin (`409 staffing.global_quota_required` nếu Admin chưa đặt năm đó, `400 staffing.quota_exceeded_admin_limit` nếu vượt trần Admin). |
| `GET /api/v1/staffing/leave-quotas/my?year=2026&month=12` | `FRONT_DESK_OFFICER` / `MANAGER` (`workflow.staffing.read`) | Tùy chọn `year`, `month` | `OfficerQuotaBalanceView` gồm hạn mức hiệu lực, `monthlyApprovedDays`, `monthlyPendingDays`, `monthlyRemainingDays`, `yearlyApprovedDays`, `yearlyPendingDays`, `yearlyRemainingDays`. |

- **Quy tắc tính số ngày nghỉ & giới hạn ca/ngày:** Mỗi cán bộ chỉ được xếp tối đa **2 ca làm việc/ngày** (`400 staffing.daily_shift_limit_exceeded` hoặc conflict `DAILY_SHIFT_LIMIT_EXCEEDED:...`). Khi tính ngày nghỉ: ngày có **2 ca làm** mà nghỉ **1 ca** tính **`0.5` ngày**, nghỉ cả 2 ca tính **`1.0` ngày**; ngày chỉ có **1 ca làm** mà xin nghỉ tính **`1.0` ngày**. Trường `approvedDays` trong `GET /api/v1/staffing/leaves/statistics` chuyển sang kiểu số thực (`double`).
- **Chặn ngay từ lúc gửi đơn:** Khi gửi `POST /leaves`, `POST/PATCH/submit /leave-drafts`, `POST /shift-change-requests`, hệ thống cộng `APPROVED + PENDING + đơn hiện tại`; nếu vượt `effectiveMonthlyDays` hoặc `effectiveYearlyDays` trả `400 staffing.quota_exceeded` / `leave.quota_exceeded` / `schedule.quota_exceeded` (và kiểm tra lại khi duyệt).
- **SQL triển khai DB:** Chạy `docs/sql/workflow-leave-quotas-and-holiday-notices.sql` trên `wardmate-db` trước khi deploy Workflow mới.

## Trợ lý AI kiểm tra hồ sơ cho cán bộ — 01/11/2026 (AI-OFFICER-ASSIST-01)

**Dùng để làm gì:** cán bộ đang thụ lý bấm một nút để AI đọc **cả bộ hồ sơ**, gồm tờ khai Word (.docx) và giấy tờ kèm theo (PDF, PNG, JPEG, DOCX). AI trích các thông tin chính, đối chiếu tờ khai với giấy tờ, liệt kê chỗ thiếu hoặc sai, và gợi ý một đoạn nhận xét.

Kết quả **chỉ để tham khảo**: API không đổi trạng thái hồ sơ, không lưu kết quả, không thay quyết định của cán bộ. Cán bộ tự sửa và tự gửi nhận xét bằng các API kiểm tra hồ sơ hiện có.

### POST `/api/v1/ai-ocr/applications/{applicationId}/dossier-assist`

- **Ai được gọi:** chỉ **cán bộ đang được phân công** hồ sơ (`assignedOfficerId` = người gọi, và người gọi không phải người nộp). MANAGER, cán bộ khác và công dân nhận 403 `ai.not_assigned_officer`.
- **Khi nào gọi:** hồ sơ đang ở `UNDER_REVIEW`, tức là sau khi cán bộ đã nhận hồ sơ. Trạng thái khác → 409 `ai.application_not_under_review`.
- **Header:** `Authorization: Bearer <access token>`. Không có token → 401.
- **Body (không bắt buộc, có thể gửi rỗng):** `{ "includeSubmissions": true, "includeSupportingDocuments": true }`.
  - `includeSubmissions`: có đọc tờ khai DOCX không.
  - `includeSupportingDocuments`: có đọc giấy tờ kèm theo không.
  - Thiếu trường nào thì coi trường đó là `true`. Cả hai `false` → 400 `ai.invalid_input`.
- **Cách BE lấy tài liệu:** BE gọi Workflow và DocumentForm **bằng chính token của cán bộ**, nên hai service đó kiểm tra quyền thêm một lần nữa.
  - Tờ khai DOCX được BE trích chữ: đoạn văn, bảng (mỗi dòng thành `a | b`), ô nhập nội dung.
  - Ghi chú (comment) của cán bộ trong file Word không được đọc.
- **Giới hạn mỗi lần gọi:**
  - Tối đa 8 tệp được phân tích; mỗi tệp tối đa 8 MiB.
  - Ảnh và PDF: tối đa 5 tệp, tổng tối đa 12 MiB.
  - Chữ trích từ DOCX: tối đa 30.000 ký tự mỗi tệp, 60.000 ký tự cho cả hồ sơ.
  - Tệp vượt giới hạn hoặc sai định dạng **không làm hỏng request**: tệp đó có `analyzed=false` kèm `skipReason`.
- **Hạn mức:** mỗi lần gọi tính **1 lượt AI** vào hạn mức ngày (AI-USAGE-01, thao tác `DOSSIER_ASSIST`) và vào giới hạn 10 lượt/phút/tài khoản.

**Kết quả 200:**
```json
{
  "applicationId": "…", "analyzedAt": "2026-11-01T02:00:00Z", "applicationStatus": "UNDER_REVIEW", "model": "gemini-…",
  "overallAssessment": "NEEDS_ATTENTION",
  "summary": "Tờ khai khớp CCCD; chưa có giấy xác nhận cư trú.",
  "files": [
    { "kind": "SUBMISSION", "id": "…", "checklistId": "…", "checklistTitle": "Tờ khai…", "fileName": "to_khai.docx", "analyzed": true, "skipReason": null },
    { "kind": "SUPPORTING_DOCUMENT", "id": "…", "checklistId": "…", "checklistTitle": "Giấy báo tử", "fileName": "scan.zip", "analyzed": false, "skipReason": "Định dạng chưa hỗ trợ (chỉ DOCX, PDF, PNG, JPEG)." }
  ],
  "extractedFields": [ { "name": "Họ tên người khai", "value": "Nguyễn Văn A", "source": "to_khai.docx" } ],
  "crossChecks": [ { "field": "Nơi cư trú", "valueInForm": "Số 12 Lê Lợi", "valueInDocument": null, "sourceDocument": null, "result": "NOT_FOUND", "note": "Chưa có giấy xác nhận cư trú." } ],
  "missingItems": [ "Giấy xác nhận cư trú" ],
  "issues": [],
  "suggestedComment": "Đề nghị ông/bà bổ sung Giấy xác nhận thông tin về cư trú…",
  "disclaimer": "Kết quả do AI tạo để cán bộ tham khảo…"
}
```

**Ý nghĩa các trường:**
- `overallAssessment`: đây **không phải** phê duyệt hay tiếp nhận.
  - `NO_ISSUES_FOUND`: AI không thấy vấn đề.
  - `NEEDS_ATTENTION`: có điểm cán bộ cần xem.
  - `INSUFFICIENT_DATA`: không đủ dữ liệu để kiểm tra.
  - Nếu AI trả `NO_ISSUES_FOUND` nhưng vẫn liệt kê vấn đề, chỗ thiếu hoặc kết quả `MISMATCH`, BE tự đổi thành `NEEDS_ATTENTION`.
- `crossChecks[].result`:
  - `MATCH`: thông tin khớp.
  - `MISMATCH`: thông tin lệch.
  - `NOT_FOUND`: không có giấy tờ để đối chiếu.
  - Giá trị AI không đọc được là `null`.
- `suggestedComment`: đoạn nhận xét gợi ý, hoặc `null` khi không có vấn đề. FE cho cán bộ **chèn vào ô nhận xét rồi tự sửa**, không tự động gửi.
- Không có trường `policyReference`: AI được yêu cầu **không trích dẫn điều luật**, vì BE chưa có nguồn luật đã kiểm chứng.

**Lỗi thường gặp:**

| HTTP | `code` | Xử lý |
|---|---|---|
| 401 | — | Đăng nhập lại |
| 403 | `ai.not_assigned_officer` | Không phải cán bộ thụ lý → ẩn nút |
| 409 | `ai.application_not_under_review` | Nhận hồ sơ trước khi dùng |
| 422 | `ai.dossier_empty` | Không có tệp nào phân tích được → kiểm tra giấy tờ đã tải lên |
| 401/403/404/409/503 | `ai.document_access_failed` | Workflow hoặc DocumentForm từ chối/lỗi |
| 429 | `ai.quota_exceeded` / `ai.daily_limit_reached` | Hết lượt AI trong ngày |
| 429 | (không có code) | Quá 10 lượt/phút |
| 429 | `ai.provider_busy` | Google Gemini quá tải hoặc hết hạn mức tạm thời. Header **`Retry-After`** (1–120 giây) cho biết khi nào thử lại; FE hiện đếm ngược, không tự gửi lại liên tục |
| 502 | `ai.invalid_response` / `ai.output_truncated` | Thử lại, hoặc phân tích từng phần (`includeSubmissions` / `includeSupportingDocuments`) |
| 503 | `ai.provider_unavailable` | Gemini vẫn lỗi sau khi BE đã tự thử lại 1 lần |
| 503 | `ai.workflow_not_configured` / `ai.document_service_not_configured` | Thiếu cấu hình URL service |

**Thay đổi chung cho mọi API AI** (chat, CCCD, tiền kiểm, dossier-assist):
- Google trả 429 → BE trả **429 `ai.provider_busy` kèm `Retry-After`**. Trước đây trường hợp này trả 503 `ai.provider_unavailable`.
- Google trả 500, 502, 503 hoặc 504 → BE **tự thử lại đúng 1 lần** sau 1 giây.

**Cấu hình AIOCR cần có** (đã có từ tính năng tiền kiểm):
- `Services__ApplicationWorkflow__BaseUrl`
- `Services__DocumentForm__BaseUrl`
- `Assistant__Enabled`
- `Gemini__Key`
- `Gemini__Model`

Không có migration.

## TASK-34 — Cấu hình hệ thống và audit cấu hình (local, 2026-11-02)

Controller: `SystemAdministrationController`, service AnalyticsSystem. Cả 5 API cần Bearer token IAM và vai trò **IT_ADMIN** được kiểm tra lại qua access-context. Manager/Citizen không được dùng. Gateway chuyển `/api/v1/system/*` tới AnalyticsSystem.

Phạm vi bản này là cấu hình Analytics và nhật ký thay đổi cấu hình; chưa thu thập thay đổi hồ sơ, người dùng, tài liệu hoặc audit từ các service khác. Không thay thế `rbac_audit_logs` của IAM.

Trước khi bật: áp dụng migration `20261102021643_SystemAdministrationAudit` vào database được cấu hình bởi `ConnectionStrings:AnalyticsDatabase` (fallback NotificationsDatabase), rồi đặt `SystemAdministration:Enabled=true`. Mặc định false: người có quyền nhận 503 `system.administration_disabled`. Bật khi còn migration pending khiến service dừng khởi động với thông báo rõ; không tự sửa database production.

| Method và route | Ai dùng, khi nào và cách gọi | Kết quả thành công |
|---|---|---|
| GET `/api/v1/system/settings` | IT_ADMIN mở trang cấu hình, không body | 200, mảng cấu hình được hỗ trợ |
| GET `/api/v1/system/settings/{key}` | Trước khi sửa, lấy `analytics.lookbackDays` và version hiện tại | 200: key, value, version, updatedBy, updatedAtUtc |
| PUT `/api/v1/system/settings/{key}` | Lưu giá trị mới cùng version vừa đọc và lý do | 200, cấu hình đã lưu và version tăng một; audit được lưu cùng giao dịch |
| GET `/api/v1/system/audit-logs` | Tra cứu thay đổi; query tùy chọn `from`, `to` dạng UTC có Z, `page=1`, `pageSize=20` | 200: items, page, pageSize, totalCount; sắp xếp mới nhất trước |
| GET `/api/v1/system/audit-logs/{id}` | Mở chi tiết một dòng lấy từ danh sách audit | 200: người sửa, khóa, giá trị trước/sau, phiên bản, lý do, IP kết nối, trace và thời gian UTC |

Body PUT ví dụ (version phải lấy từ GET, không dùng cố định):

```json
{ "value": 14, "expectedVersion": 0, "reason": "Tổng hợp lại hai tuần gần nhất" }
```

`analytics.lookbackDays` nhận số nguyên 1–366, được lịch Hangfire đọc ở lần chạy tiếp theo. Không kích hoạt rebuild ngay; muốn chạy ngay dùng API rebuild hiện có. Chưa có bản ghi thì GET trả giá trị cấu hình môi trường (mặc định 7), version=0, thông tin người/thời gian cập nhật null. Database override có ưu tiên khi tính năng bật. Không nhận JWT key, connection string hay khóa tùy ý.

Lỗi và xử lý:
- 400: giá trị ngoài khoảng, lý do rỗng hoặc sau trim không đủ 3–500 ký tự, version âm, query ngày không phải UTC hoặc phân trang sai. Sửa dữ liệu rồi gửi lại. Không nhập dữ liệu cá nhân/mật khẩu vào lý do.
- 401: đăng nhập/token không hợp lệ; đăng nhập lại. 403: cần IT_ADMIN; không sửa token thủ công.
- 404: khóa không được hỗ trợ hoặc ID audit không tồn tại; kiểm tra danh sách GET.
- 409 `system.setting_conflict`: người khác đã sửa. Đọc lại cấu hình, kiểm tra thay đổi rồi mới gửi version mới; không tự ghi đè.
- 503: tính năng chưa bật hoặc IAM không khả dụng. Kiểm tra cấu hình/migration/kết nối IAM; không bỏ phân quyền.

Không có API sửa/xóa audit. Middleware chỉ lấy IP/trace; giao dịch nghiệp vụ mới ghi audit. Không lưu token hoặc request body vào audit. API này chưa được rollout Azure.

### TASK-34 mở rộng — Audit nghiệp vụ liên service

Phần mở rộng này bổ sung thu thập thay đổi trên 37 bảng nghiệp vụ của 7 DbContext, thay cho giới hạn chỉ audit cấu hình ở bản đầu. Danh sách bảng nằm trong 7 migration `*_TransactionalAuditSource*DbContext` của từng service. Không tự tạo lại lịch sử trước khi migration được áp dụng.

Controller mới: `BusinessAuditController`, thuộc AnalyticsSystem. Hai API dùng JWT IAM và vai trò IT_ADMIN; FE không gửi actor hoặc chữ ký máy chủ.

| Method/route | Mục đích và cách gọi | Kết quả |
|---|---|---|
| GET `/api/v1/system/audit-events` | IT_ADMIN mở nhật ký nghiệp vụ. Query tùy chọn `from`, `to` UTC có Z; `source`, `entity`, `actorId`, `traceId`; `page=1`, `pageSize=20`. Không body. | 200: `items`, `page`, `pageSize`, `totalCount`, mới nhất trước; rỗng là chưa có sự kiện khớp bộ lọc. |
| GET `/api/v1/system/audit-events/{id}` | Mở một sự kiện bằng `eventId` lấy từ danh sách. Không body. | 200: thông tin nguồn, bảng, khóa bản ghi, thao tác, trường thay đổi, actor/IP/trace/thời gian. |
| POST `/internal/audit/events` | Chỉ relay backend gọi; ẩn Swagger. JSON theo `BusinessAuditMessage`, có `X-Audit-Source`, `X-Audit-Time`, `X-Audit-Signature` HMAC. FE không gọi API này. | 204 khi tiếp nhận hoặc gửi lại cùng sự kiện; không tạo bản sao. |

`source`: `iam`, `catalog`, `workflow`, `documentform`, `aiocr`, `analytics`, `notifications`.
Mỗi item có `eventId`, `source`, `schema`, `entity`, `entityKey`, `action` (INSERT/UPDATE/DELETE), `before`, `after`, `actorId`, `clientIp`, `traceId`, `occurredAtUtc`.
`before`/`after` chỉ giữ giá trị của các trường trạng thái, ID và một số trường kỹ thuật được cho phép; giá trị khác là `[REDACTED]`. FE hiển thị “Đã ẩn” và không coi đây là giá trị thật. Actor/IP có thể null với tác vụ nền hoặc SQL trực tiếp. Đây là nhật ký thay đổi dữ liệu, không phải lịch sử tất cả lượt đọc/đăng nhập.

Ví dụ lọc: `/api/v1/system/audit-events?source=workflow&entity=applications&page=1&pageSize=20`.

Lỗi đọc: 400 nếu ngày không UTC, from lớn hơn to, source sai hoặc page/pageSize ngoài giới hạn (page 1–100000, pageSize 1–100); sửa query. 401 đăng nhập lại; 403 cần IT_ADMIN; 404 kiểm tra eventId; 503 kiểm tra bật tính năng và IAM. Lỗi DB thực tế vẫn cần điều tra log, không trả dữ liệu rỗng thay lỗi.

Lỗi ingestion: 401 sai nguồn/chữ ký hoặc thời gian lệch quá 5 phút; kiểm tra khóa đúng nguồn và đồng hồ. 400 sai hợp đồng hoặc giá trị chưa che; sửa producer. 409 cùng eventId nhưng nội dung khác; không ghi đè sự kiện. 413 body lớn hơn 64 KiB. Relay giữ sự kiện và thử lại sau 60 giây nếu chưa nhận 200/204. Quản trị vận hành theo dõi `audit_transport.outbox`, không dùng JWT của người dùng làm khóa HMAC.

IP mặc định là peer kết nối. Có thể cấu hình `Audit:TrustedProxies` bằng các IP proxy thực đã xác minh để xử lý một hop X-Forwarded-For; bỏ trống thì không tin header. Không cam kết IP trình duyệt nếu chưa cấu hình đúng mạng. Apply migrations trước khi bật `Audit:RelayEnabled`; collector cần `SystemAdministration:Enabled=true`. Không có API xóa/sửa sự kiện hoặc tự purge dữ liệu.
## TASK-35 — Health monitoring (local implementation, 2026-11-03)

Controller `SystemHealthController` trong AnalyticsSystem; yêu cầu JWT IAM role IT_ADMIN.
GET `/api/v1/system/health/services`: mở trang giám sát, không body; 200 mảng trạng thái mới nhất.
GET `/api/v1/system/health/services/{serviceName}`: mở service lấy tên từ danh sách; 200 chi tiết,
404 nếu tên chưa cấu hình. GET `/api/v1/system/health/history`: xem lịch sử, query service,
from/to UTC có Z, page 1..100000, pageSize 1..100; 200 items/page/pageSize/totalCount.
Ngày đảo ngược hoặc phân trang sai trả 400; sửa query rồi gọi lại. Chưa đăng nhập 401,
sai role 403, chưa bật SystemHealth:Enabled trả 503; operator áp dụng migration trước khi bật.
DTO: id, serviceName, status, httpStatus, responseTimeMs, errorCode, checkedAtUtc.
Unknown/not_checked nghĩa chưa kiểm tra; Unknown/stale_observation nghĩa mẫu cũ quá hai chu kỳ,
FE không hiển thị Healthy dựa trên mẫu cũ. Lịch sử giữ nguyên kết quả lúc đo.
Worker đọc SystemHealth:Targets:{serviceName}=URL readiness từ cấu hình operator,
IntervalSeconds mặc định 300. Các endpoint không nhận URL từ FE. Chưa triển khai check-now/backup APIs.

### TASK-35 — Yêu cầu kiểm tra ngay

`POST /api/v1/system/health/check-now`, controller SystemHealthController, JWT IT_ADMIN.
Không body. Dùng khi quản trị muốn đo lại sau khi xử lý sự cố. Trả 202 `{requestId,status:"Queued"}`
sau khi lưu yêu cầu vào analytics.health_check_requests. Nếu có yêu cầu pending, trả ID đó để tránh
spam. Worker kiểm tra hàng đợi mỗi 5 giây; thời gian hoàn tất phụ thuộc số target và timeout.
202 chỉ xác nhận đã nhận yêu cầu. FE đọc lại GET services/history và so thời gian checkedAtUtc.
401/403: đăng nhập tài khoản có quyền; 503 health_disabled: operator bật cấu hình sau migration.

### TASK-35 — Backup metadata và tạo yêu cầu (đang hoàn thiện runner)

Controller SystemBackupsController, AnalyticsSystem, JWT IT_ADMIN.
GET `/api/v1/system/backups` query service/page/pageSize: 200 danh sách phân trang.
GET `/api/v1/system/backups/{id}`: 200 chi tiết hoặc 404. FE dùng để theo dõi trạng thái,
không có connection string hoặc URL Blob trong DTO.
POST `/api/v1/system/backups` nhận `{ "serviceName":"documentform", "reason":"Backup before migration" }`.
202 chỉ khi yêu cầu được lưu; 409 khi service có Queued/Running; 400 khi lý do không đạt 3..500
ký tự; 404 target chưa cấu hình; 503 nếu chức năng/runner chưa bật. 401/403 theo IAM.
Hiện runner chưa triển khai: giữ SystemBackups:RunnerProvisioned=false, POST trả 503 có chủ đích.
Không bật cờ để bỏ qua điều kiện này. GET dùng khi SystemBackups:Enabled=true sau migration.
Chưa có POST verify, backup tự động hoặc restore drill; không coi API metadata là backup đã hoạt động.

### TASK-35 — Yêu cầu xác minh file sao lưu (Verify)

`POST /api/v1/system/backups/{id}/verify`, controller SystemBackupsController, JWT IT_ADMIN.
Không body. Dùng để xác minh tính toàn vẹn của file backup sau khi tạo thành công.
Xác minh tải stream từ Blob, kiểm tra kích thước, tính lại SHA-256 đối chiếu và kiểm tra magic bytes `PGDMP`.
Trả `200 OK` với DTO cập nhật `status: "Verified"`, `verifiedAtUtc: "<timestamp>"`.
Lỗi: 404 không tìm thấy hoặc file blob mất (`system.backup_file_missing`); 409 đang chạy/chờ (`system.backup_in_progress`);
400 nếu job đã failed (`system.backup_failed`), không có file lưu trữ (`system.backup_missing_storage`), checksum mismatch (`system.backup_checksum_mismatch`), hoặc định dạng file hỏng (`system.backup_invalid_archive`).

### TASK-35 — Lịch chạy và chính sách dọn dẹp (Retention)

- `SystemBackupWorker` chạy ngầm, tự động chuyển job `Running` bị treo khi restart sang `Failed` (`worker_restarted_interrupted`).
- Retention định kỳ dọn `service_health_logs` > 30 ngày và `system_backup_logs` > 30 ngày (xóa blob tương ứng).
- Nguyên tắc an toàn: LUÔN BẢO LƯU tối thiểu 1 bản backup đã xác minh (`Verified`) mới nhất của mỗi service, không bao giờ xóa hết.

### TASK-36 — Bộ sưu tập API Postman & Hướng dẫn Tích hợp (Postman Export & Swagger)

- **Postman Collection v2.1.0:** `docs/postman/wardmate-api-collection.json` bao phủ toàn diện 6 microservices (IAM, Catalog, Workflow, DocumentForm, AIOCR, AnalyticsSystem).
- **Postman Environment:** `docs/postman/wardmate-environment.json` cấu hình sẵn `base_url`, `analytics_url`, `ward_code`, và các biến token theo vai trò (`token`, `it_admin_token`, `manager_token`, `officer_token`, `citizen_token`).
- **Cơ chế tự động hóa Token:** Endpoint `POST /api/v1/auth/login` tích hợp sẵn test script tự động lưu `accessToken` vào biến môi trường `token` và `it_admin_token` ngay khi đăng nhập thành công.
- **Tài liệu Swagger:** Cả 6 microservices đều cung cấp Swagger OpenAPI 3.0 tại `/swagger/index.html` và định tuyến tập trung qua Gateway.
- **Tối ưu hóa chỉ mục DB & Vector Tuning:** Cung cấp script SQL tối ưu 40+ chỉ mục B-Tree/GIN trên 35 bảng hệ thống (`docs/sql/task36-database-optimization-indexes.sql`) và cấu hình pgvector HNSW cho AIOCR (`docs/sql/task36-vector-hnsw-tuning.sql`, `docs/vector-hnsw-tuning-guide.md`).


### TASK-35 Verify correction — 2026-11-03

POST backups/{id}/verify chỉ thành công sau tải Blob, so kích thước/SHA256 và pg_restore --list.
Không dùng file local làm fallback. Thiếu storage/verifier trả 503; thiếu file 404;
size/checksum/archive sai 400. FE không tự retry POST; đọc lại bản ghi sau lỗi.
Verified chỉ là kiểm tra archive, không đồng nghĩa restore drill đã đạt.

## Cập nhật 08/11/2026 — Hiển thị tên thay cho mã ID (FE-REQ BE-A → BE-E)

Nguồn: yêu cầu FE ngày 06–07/11. Tất cả trường mới là **snapshot họ tên** lưu tại thời điểm thao tác, cho phép null; dữ liệu cũ trả `null` và FE tiếp tục hiện mã rút gọn. Chỉ trả họ tên, không trả email/số điện thoại/CCCD. Không mở thêm quyền đọc danh bạ cho Front Desk.

| Mã | API | Thay đổi | Ghi chú cho FE |
|---|---|---|---|
| BE-B | `GET /api/v1/admin/users`, `GET /api/v1/manager/officers` | `search` tìm thêm theo **username**; ký tự `@` ở đầu được bỏ | Ký tự `%`, `_`, `\` vẫn được hiểu là chữ, không phải wildcard |
| BE-C | `PUT /api/v1/rbac/users/{userId}/roles/{roleId}`, mới `PUT /api/v1/rbac/users/{userId}/role` | Mỗi tài khoản một vai trò; không gán IT_ADMIN qua luồng nhân sự | Xem API 27 và 27b. Tài khoản cũ đang có nhiều vai trò giữ nguyên cho đến khi được đổi bằng API 27b |
| BE-A | Chi tiết hồ sơ của cán bộ/Manager (`assignmentHistory[]`), `GET /api/v1/manager/applications/{id}/assignments`, response của `POST /api/v1/manager/applications/{id}/assignments` | Thêm `fromOfficerName`, `toOfficerName`, `actorName` | Áp dụng cho CLAIM, RELEASE, ASSIGN, TRANSFER ghi từ 08/11. Công dân vẫn nhận `assignmentHistory: null` |
| BE-D | `GET /api/v1/analytics/feedback`, `GET/POST /api/v1/citizen/feedback/{applicationId}` | FeedbackDto thêm `applicationCode`, `procedureTitle`, `applicantName` | Lấy từ hồ sơ của chính công dân lúc đánh giá. Phản hồi cũ trả null; FE có thể tự tra chi tiết hồ sơ như hiện tại |
| BE-E | `GET /api/v1/staffing/consultations`, `GET /api/v1/applications/{id}/consultations` và các API tạo/trả lời/đóng tham vấn | Thêm `applicationCode`, `specialistName`, `requestedByName`, `closedByName` | Lưu khi Manager tạo và khi đóng tham vấn |
| BE-E | `GET/POST /api/v1/staffing/closures`, `POST /api/v1/staffing/closures/national`, `POST /api/v1/staffing/closures/{id}/cancel` | ClosureDto thêm `wardName`, `createdByName`, `cancelledByName` | `wardName` null với ngày lễ toàn quốc; nếu IAM không trả được danh sách phường lúc khai báo thì `wardName` null, việc khai báo vẫn thành công |

**Hồ sơ cũ thiếu tên người nộp (BE-D):** từ 29/10 Workflow đã lưu `applicantName` khi nộp/nộp lại cho mọi vai trò, lấy họ tên từ hồ sơ cá nhân IAM. Hồ sơ nộp trước đó được điền bù bằng `docs/sql/workflow-applicant-name-backfill.sql` (vận hành chạy 2 bước: IAM rồi Workflow). Công dân chưa có hồ sơ cá nhân vẫn có `applicantName = null`.

**Triển khai:** Workflow cần `docs/sql/workflow-display-name-snapshots.sql` (10 cột) **trước** khi deploy image mới; Analytics cần `docs/sql/analytics-feedback-display-snapshots.sql` (3 cột). IAM không có migration. Deploy lại IAM, Workflow, Analytics.


### Tham vấn từ cán bộ đang xử lý (12/11/2026)

Các đường dẫn bên dưới dùng tiền tố `/api/v1/applications/{applicationId}/consultations`, trừ hộp việc. Dùng JWT của đúng người thực hiện. ID là ID hồ sơ Workflow, không phải ID thủ tục. Các thao tác thành công trả 200.

| Thao tác | Ai gọi, lúc nào | Dữ liệu và kết quả |
|---|---|---|
| POST `requests` | A đang phụ trách hồ sơ cần ý kiến | Gửi `{ "expectedAssignmentVersion": 1, "question": "Cần đối chiếu giấy tờ nào?" }`. Dùng phiên bản thật của hồ sơ. Nhận yêu cầu PENDING_DISPATCH, specialistId còn null. |
| GET `/api/v1/staffing/consultations?status=PENDING_DISPATCH` | Manager mở hộp việc | Trả items, page, pageSize, total; bỏ status để xem mọi trạng thái trong phạm vi. |
| GET `specialist-candidates` | Manager chọn B | Không có body. Hiện fullName, eligible và blockingReasons. Đủ điều kiện góp ý không đồng nghĩa đủ điều kiện tiếp nhận. Trong chế độ test (`Staffing:SkipShiftCheck=true`), trả thêm header `X-Staffing-Shift-Check: skipped` và bỏ qua kiểm tra `NO_ACTIVE_SHIFT`. |
| POST `{id}/dispatch` | Manager gửi câu hỏi cho B | Gửi expectedVersion của yêu cầu và specialistId của B. Trả OPEN; A vẫn phụ trách. Có thể giao cho B ngay cả khi B đang có phiếu tham vấn khác chưa đóng trên cùng hồ sơ. |
| POST `{id}/answer` | B trả lời | Gửi expectedVersion, text và willingToTakeOver (true nếu đề nghị nhận hồ sơ). Trả ANSWERED; chưa chuyển hồ sơ. |
| POST `{id}/close` | Manager quyết định | Gửi expectedVersion, text (lý do), decision. DECLINE_REQUEST khi đang chờ; KEEP_ASSIGNEE sau trả lời; TRANSFER_TO_SPECIALIST sau trả lời cần thêm expectedAssignmentVersion hiện tại. Trả CLOSED. Tải lại hồ sơ để hiển thị cán bộ và phiên bản phân công mới. |

Phiên bản yêu cầu lấy từ trường version trong phản hồi trước, khác với assignmentVersion của hồ sơ. Khi gặp 409 tải lại cả hai trước khi quyết định lại; 422 kiểm tra quyền, lịch, chuyên môn và việc B đồng ý nhận; 403 kiểm tra tài khoản/quyền; 404 kiểm tra hồ sơ và phường; 503 thử lại khi IAM/Catalog hoạt động. Không đổi người phụ trách chỉ vì đã nhận được câu trả lời. Luồng Manager trực tiếp mở tham vấn bằng POST ở đường dẫn gốc vẫn dùng được.


## Mobile, ảnh đại diện và chatbot hỏi lại — 12/11/2026 (MOBILE-1112)

Các API dưới đây dùng chung cho Web và app Mobile. App native gửi Bearer token như Web; đăng nhập Mobile xem mục "Đăng nhập trên Mobile" (header `X-Client-Type: Mobile`). Mọi đường dẫn đi qua Gateway như cũ.

### Ảnh đại diện (IAM, PROFILE-AVATAR-01)

**`PUT /api/v1/users/me/avatar`** — Tải hoặc đổi ảnh đại diện của chính mình. Mọi tài khoản đã đăng nhập (người dân, cán bộ, quản lý, quản trị) đều dùng được. Gửi `multipart/form-data` với trường `file`: ảnh JPEG, PNG, WebP hoặc HEIC/HEIF (ảnh iPhone), tối đa 10 MB. Server tự xoay ảnh theo hướng chụp, cắt giữa thành hình vuông 512×512, xóa toàn bộ thông tin ẩn trong ảnh (vị trí GPS, máy chụp) và lưu dạng JPEG (thường dưới 100 KB). Thành công 200 `{ "avatarUrl": "/api/v1/users/{id}/avatar?v=...", "updatedAt": "..." }`. Lỗi 400: `iam.avatar_empty` (chưa chọn tệp), `iam.avatar_too_large` (> 10 MB), `iam.image_unsupported` (không phải ảnh hỗ trợ), `iam.image_unreadable` (tệp hỏng hoặc kích thước điểm ảnh quá lớn). Khắc phục: chọn ảnh khác; trên điện thoại có thể nén trước khi gửi để tải nhanh hơn.

**`DELETE /api/v1/users/me/avatar`** — Xóa ảnh, quay về ảnh mặc định. Luôn 204, kể cả khi chưa có ảnh.

**`GET /api/v1/users/{userId}/avatar`** — Lấy ảnh JPEG. Cần đăng nhập. Được xem: ảnh của chính mình; cán bộ xem ảnh mọi người; người dân xem ảnh của cán bộ. Người dân **không** xem được ảnh người dân khác; trường hợp này và trường hợp chưa có ảnh đều trả 404 `iam.avatar_not_found` (FE hiện ảnh mặc định, không báo lỗi). Có `ETag` và `Cache-Control: private, max-age=86400`; URL đổi tham số `v` mỗi lần đổi ảnh nên cache an toàn.

**Lấy URL ảnh:** `GET /api/v1/users/me` có thêm `avatarUrl` (null nếu chưa có ảnh). Vì ảnh cần Bearer token, thẻ `<img src>` trên Web không tự gửi token: FE tải bằng `fetch` có header rồi dùng `URL.createObjectURL(blob)`; app Mobile truyền header Authorization vào widget ảnh (ví dụ `Image.network(url, headers: {...})`). Đường dẫn là tương đối, ghép với địa chỉ Gateway.

### Ảnh chụp từ điện thoại (DOC-HEIC-01)

- **Giấy tờ kèm theo** `POST /api/v1/applications/{applicationId}/supporting-documents`: nhận thêm `.heic`, `.heif`, `.webp`. Server chuyển sang JPEG (xoay theo hướng chụp, xóa thông tin GPS, cạnh dài tối đa 3000 px), lưu tên `.jpg`, `contentType: image/jpeg` để cán bộ xem trực tiếp trên trình duyệt. Ảnh JPEG/PNG và PDF giữ nguyên như cũ. Ảnh HEIC hỏng trả 400 `document.unsupported_file_type`.
- **Đọc CCCD** `POST /api/v1/ai-ocr/cccd/extract` và tiền kiểm `POST /api/v1/ai-ocr/documents/verify`: nhận thêm ảnh WebP và HEIC/HEIF (gửi thẳng cho AI, không đổi định dạng).

### Thông báo đẩy tới điện thoại (AnalyticsSystem, PUSH-01)

Thông báo đẩy dùng Firebase Cloud Messaging (miễn phí). **Mặc định tắt**; khi tắt, app vẫn gọi đăng ký được nhưng không có tin đẩy nào được gửi. Bật bằng cấu hình `Push:Enabled=true` cùng `Push:Fcm:ProjectId`, `Push:Fcm:ClientEmail`, `Push:Fcm:PrivateKey` (lấy từ khóa service account của dự án Firebase; khóa đặt trong secret, không ghi vào tài liệu).

**`PUT /api/v1/system/push-devices`** — App gọi sau khi đăng nhập và mỗi khi Firebase cấp token mới. Body `{ "token": "<FCM token>", "platform": "ANDROID" | "IOS" | "WEB", "appVersion": "1.0.0" }`. 204. Gọi lại cùng token chỉ cập nhật thời điểm. Token đang gắn với tài khoản khác trên cùng máy được chuyển sang tài khoản đang đăng nhập. Mỗi tài khoản giữ tối đa 10 thiết bị mới nhất. Lỗi 400: `push.invalid_token` (token 20–1024 ký tự, không có khoảng trắng), `push.invalid_platform`, `push.invalid_version` (appVersion ≤ 50 ký tự).

**`POST /api/v1/system/push-devices/unregister`** — App gọi khi đăng xuất, **trước** khi xóa access token, body `{ "token": "..." }`. 204 (token không có cũng 204). Không gọi bước này thì máy vẫn nhận tin của tài khoản cũ tới khi đăng nhập tài khoản khác.

**Nội dung tin đẩy:** tiêu đề và nội dung rút gọn của thông báo trong app; `data` gồm `notificationId`, `type`, `actionUrl`, `applicationId` (đều là chuỗi). App dùng `actionUrl` để mở đúng màn hình và gọi `MarkRead(notificationId)` khi người dùng mở. Mọi thông báo trong app (IN_APP) đã gửi hợp lệ cho người nhận đều được đẩy thêm; thông báo chậm hơn 1 ngày không đẩy. Kênh Android dùng `channel_id = "wardmate_default"` (app tạo kênh này).

### Cấu hình cho app (MOBILE-01)

**`GET /api/v1/system/app-config`** — Không cần đăng nhập. App gọi khi mở để biết có phải cập nhật không. Trả:

```json
{ "android": { "minVersion": "1.0.0", "latestVersion": "1.2.0", "storeUrl": "..." },
  "ios": { "minVersion": null, "latestVersion": null, "storeUrl": null },
  "maintenance": false, "maintenanceMessage": null,
  "deepLinkScheme": "wardmate", "webBaseUrl": "https://...", "pushEnabled": false }
```

Cách dùng: phiên bản app nhỏ hơn `minVersion` → bắt cập nhật (mở `storeUrl`); nhỏ hơn `latestVersion` → gợi ý cập nhật; `maintenance = true` → hiện `maintenanceMessage`. Giá trị null nghĩa là chưa cấu hình, app bỏ qua. Cấu hình bằng `MobileApp:Android:MinVersion`… trong AnalyticsSystem; cache 5 phút.

**Deep link:** đường dẫn trong `actionUrl` của thông báo và đường dẫn tra cứu QR là đường dẫn của Web. App mở được trực tiếp khi FE đặt tệp `/.well-known/assetlinks.json` (Android) và `/.well-known/apple-app-site-association` (iOS) trên tên miền Web (`webBaseUrl`); hai tệp này do FE/hosting phục vụ, không đi qua Backend. Nếu dùng scheme riêng thì lấy `deepLinkScheme`.

### Chatbot hỏi lại và gợi ý câu hỏi (AIOCR, CHAT-QUALITY-01)

`POST /api/v1/ai/chat/completions` giữ nguyên request. Response thêm (FE cũ bỏ qua được):

- `messageId`: mã câu trả lời, dùng để gửi đánh giá.
- `needsClarification`: `true` khi chatbot chưa chắc người dân cần gì (ví dụ "làm khai sinh" mà có nhiều trường hợp) và đang **hỏi lại một câu**; `answer` khi đó nêu ngắn các khả năng và câu hỏi.
- `suggestedQuestions`: tối đa 4 câu. Khi đang hỏi lại: các lựa chọn trả lời nhanh (ví dụ "Tôi đăng ký khai sinh cho con mới sinh"). Khi đã trả lời: câu hỏi tiếp theo người dân hay cần. FE hiện thành nút; bấm nút thì gửi đúng chữ đó làm `message` tiếp theo, giữ `conversationId`.

Cách trả lời mới: câu đầu trả lời thẳng; sau đó chỉ các mục có thông tin ("Giấy tờ cần chuẩn bị", "Nộp ở đâu, nộp thế nào", "Phí, lệ phí", "Thời gian giải quyết", "Lưu ý"); lời lẽ đời thường, khoảng 250 từ; nếu còn điểm chưa chắc về hoàn cảnh người dân thì kết thúc bằng một câu hỏi kiểm tra lại. Câu hỏi ngắn tiếp nối ("còn phí thì sao", "trường hợp 2") được tìm nguồn cùng câu hỏi trước, nên trả lời đúng thủ tục đang nói. `GET /api/v1/ai/chat/sessions/{id}/messages` mỗi tin có thêm `needsClarification`, `suggestedQuestions`, `feedbackHelpful`.

**Câu hỏi gộp nhiều ý (CHAT-CONTEXT-01, 26/11/2026).** Hỏi "Đăng ký hộ kinh doanh cần giấy tờ gì, lệ phí bao nhiêu và mất bao lâu?" trước đây có thể trả "chưa có thông tin về giấy tờ" hoặc thiếu dòng đầu danh sách giấy tờ, vì chỉ 5 đoạn điểm cao nhất được đưa cho AI. Nay chatbot kèm thêm đủ mục Thành phần hồ sơ, phí/thời hạn, trình tự của thủ tục khớp nhất theo ý người dân hỏi, và trả lời lần lượt từng ý. Request/response không đổi; `citations` có thể nhiều hơn 5 mục. "Tìm thử nguồn" (`POST /api/v1/ai/knowledge/search`) không đổi, nên kết quả ở đó ít hơn các nguồn chatbot dùng là đúng.

### Đánh giá câu trả lời (CHAT-FEEDBACK-01)

**`POST /api/v1/ai/chat/messages/{messageId}/feedback`** — Người dân bấm "Hữu ích"/"Chưa đúng" dưới câu trả lời. Không cần đăng nhập nếu cuộc trò chuyện là của khách. Body `{ "helpful": false, "reason": "NOT_WHAT_I_ASKED", "comment": "Tôi hỏi lệ phí" }`; `reason` (khi `helpful = false`, tùy chọn) là một trong `WRONG_INFO` (sai thông tin), `NOT_WHAT_I_ASKED` (không đúng điều tôi hỏi), `HARD_TO_UNDERSTAND` (khó hiểu), `MISSING_INFO` (thiếu thông tin), `OTHER`; `comment` ≤ 1000 ký tự. 204; đánh giá lại thì ghi đè. Lỗi: 400 `chat.invalid_feedback`; 404 `chat.message_not_found` (không phải câu trả lời của chatbot trong cuộc trò chuyện của người gọi).

**`GET /api/v1/ai/knowledge/chat-feedback?helpful=false&pageNumber=1&pageSize=20`** — PROCEDURE_MANAGER/IT_ADMIN (quyền `knowledge.manage`) xem đánh giá, mới nhất trước: `messageId`, `sessionId`, `question` (câu hỏi ngay trước), `answer`, `grounded`, `needsClarification`, `helpful`, `reason`, `comment`, `ratedAt`. Dùng để biết câu hỏi nào kho kiến thức trả lời sai/thiếu và bổ sung tài liệu. Bỏ `helpful` để xem tất cả.

### Cần chạy trước khi deploy

- IAM: `docs/sql/iam-user-avatar.sql` (bảng `user_avatars`, cột `users.avatar_updated_at`).
- AnalyticsSystem: `docs/sql/analytics-push-devices.sql` (bảng `push_devices`).
- AIOCR: `docs/sql/aiocr-chat-quality-feedback.sql` (các cột hỏi lại, gợi ý, đánh giá trong `chat_messages`).
- IAM và DocumentForm có thư viện xử lý ảnh mới (Magick.NET, miễn phí); cần build lại image.


## Tệp theo lần gửi và so sánh tờ khai — 17/11/2026 (DOC-FILEVER-01)

Mục đích: tab "So sánh các lần gửi" của cán bộ thấy được công dân đã thay tệp nào và sửa gì trong tờ khai Word, không chỉ `formData` và danh mục giấy tờ. Trước đây tệp mới thay tham chiếu tệp cũ nên không còn dấu vết lần gửi trước.

**Cách hoạt động:** mỗi khi công dân nộp (`POST /api/v1/applications/{id}/submit`) hoặc nộp lại (`POST /api/v1/applications/{id}/resubmit`), Workflow nhờ DocumentForm ghi lại danh sách tệp hiện có (tờ khai DOCX và giấy tờ tải lên) cho lần gửi sắp tạo, kèm SHA-256 của từng tệp. Tệp cũ không bị xóa khỏi kho khi công dân sửa, nên mở lại được. Nếu bước ghi lỗi, việc nộp vẫn thành công (chỉ ghi log); lần gửi đó sẽ không có danh sách tệp. Các lần gửi trước ngày triển khai cũng không có dữ liệu tệp.

**`GET /api/v1/applications/{applicationId}/contents`** (đã có): mỗi phần tử `submissions` và `supportingDocuments` có thêm `createdAtUtc` (lúc tải lên) và `updatedAtUtc` (lúc sửa gần nhất). FE so với `submittedAt` của lần gửi trước để gắn nhãn "Mới cập nhật sau lần gửi N".

**`GET /api/v1/applications/{applicationId}/file-versions?versionNumber={n}`** — Cán bộ đang thụ lý hồ sơ (không phải người nộp) hoặc cán bộ được tham vấn. Bỏ `versionNumber` để lấy mọi lần gửi. Trả mảng:
`{ id, checklistId, sourceType ("SUBMISSION" | "SUPPORTING_DOCUMENT"), sourceId, applicationVersionNumber, fileName, fileSizeBytes, contentType, sha256, sourceUpdatedAtUtc, createdAtUtc }`.
Cách FE đánh dấu giữa lần gửi A và B theo từng mục: tệp có ở B mà không có ở A (theo `sourceId`) → **mới**; có ở A mà không có ở B → **bị xóa**; cùng `sourceId` hoặc cùng mục nhưng `sha256` khác → **bị thay**; `sha256` giống → **không đổi**. `sha256` rỗng nghĩa là tệp không còn trong kho lúc ghi (không xác định). Mảng rỗng: lần gửi đó chưa có dữ liệu tệp. Lỗi: 400 `document.invalid_version`; 403/404 không phải cán bộ thụ lý; 503 `document.workflow_unavailable`.

**`GET /api/v1/applications/{applicationId}/file-versions/{fileVersionId}/download`** — Tải tệp của một lần gửi (bản cũ hoặc mới) để mở cạnh nhau. Cùng quyền như trên. 404 `document.file_version_not_found` khi id không thuộc hồ sơ hoặc tệp đã mất khỏi kho.

**`GET /api/v1/applications/{applicationId}/file-versions/diff?fromVersion=1&toVersion=2&checklistId={id}`** — So sánh tờ khai Word của một mục giữa hai lần gửi. Chỉ trả các dòng **có thay đổi**, cùng dạng `FieldDiffDto` của `/diff` bên Workflow: `{ fieldKey, fieldLabel, oldValue, newValue, hasChanged: true, associatedComments: [], oldExists, newExists }`.
- Tờ khai điền trực tuyến (có dữ liệu ô điền ở cả hai lần): so từng ô; `fieldKey` = `/docx/{checklistId}/{tên ô}`, `fieldLabel` = tên ô.
- Tờ khai DOCX sửa trực tiếp (mẫu không có ô định danh sau khi điền): so **theo đoạn văn** (gồm cả ô trong bảng). Đoạn bị sửa → một dòng cũ/mới với nhãn "Đoạn N"; đoạn thêm → "Đoạn N (thêm mới)" (`oldExists: false`); đoạn bị xóa → "Đoạn N (bản cũ, đã xóa)" (`newExists: false`).
- Hai lần cùng `sha256` → mảng rỗng.
- Lỗi: 400 `document.invalid_version` (hai số giống nhau hoặc < 1), 400 `document.invalid_checklist`; 404 `document.file_version_not_found` (mục không có tờ khai ở cả hai lần); 503 `document.docx_unreadable` (tệp hỏng/mất: mở hai bản để đối chiếu thủ công).

**`PUT /api/v1/applications/{applicationId}/file-versions/{versionNumber}`** — Chỉ Workflow gọi (bằng token người nộp) ngay trước khi tạo lần gửi; FE **không** gọi. Chỉ nhận đúng lần gửi kế tiếp khi hồ sơ đang DRAFT/NEED_REVISION; sau khi lần gửi được tạo thì bản ghi không sửa được (409 `document.invalid_version` / `document.application_locked`).

**Triển khai:** chạy `docs/sql/documentform-submission-file-versions.sql` (bảng `document.submission_file_versions`); deploy **DocumentForm trước**, rồi Workflow, rồi Gateway (route mới `/api/v1/applications/{applicationId}/file-versions` và `/file-versions/{**catch-all}` → DocumentForm).

## Sửa lỗi BE sau kiểm thử toàn hệ thống — 28/11/2026 (FIX-FULLTEST-1128)

Đợt này không thêm endpoint mới; chỉ thêm trường vào phản hồi (FE cũ bỏ qua được) và đổi câu chữ. Phải chạy SQL trước khi deploy dịch vụ tương ứng (xem cuối mục).

**Hồ sơ có tên trường hợp — `GET /api/v1/applications/{id}`, `GET /api/v1/officer/applications/{id}`, `POST /api/v1/applications` (M-06).** Phản hồi `ApplicationDto` có thêm `caseName` cạnh `caseCode`. Đây là tên trường hợp chụp lúc tạo hồ sơ nên vẫn đúng khi thủ tục đã ẩn hoặc đổi tên. FE hiện "Trường hợp: {caseName}"; `caseName` null (hồ sơ tạo trước 28/11/2026, hoặc thủ tục không đặt tên) thì hiện `caseCode` như cũ, không tra tên từ thủ tục công khai (thủ tục ẩn sẽ không tra được). Danh sách hồ sơ (`ApplicationSummaryDto`) chưa có trường này.

**Thống kê thủ tục có tên — `GET /api/v1/analytics/procedures` (M-10).** Mỗi phần tử `items[]` có thêm `procedureTitle` (tên thủ tục lấy từ hồ sơ của phường, có cả thủ tục đã ẩn). FE dùng `procedureTitle`; chỉ khi null mới tự tra hoặc hiện "Thủ tục không còn trong danh mục", không hiện GUID.

**Chỉ số "Đã tiếp nhận tại quầy" — `GET /api/v1/analytics/overview`, `/trends`, `/procedures` (M-11).** Đối tượng `totals` có thêm `officiallyReceivedCount`: số hồ sơ được cán bộ ghi nhận tiếp nhận tại quầy (`OFFICIALLY_RECEIVED`) trong khoảng ngày. Lưu ý `receivedCount` hiện có là số hồ sơ **gửi tiền kiểm lần đầu**, không phải tiếp nhận tại quầy; FE nên đặt nhãn rõ hai ô này. Số liệu ngày hôm nay được tổng hợp lại mỗi giờ từ 07:10 đến 18:10 (giờ Việt Nam), nên có thể chậm tới 1 giờ; xem `coverage.latestRefreshAtUtc`. Ngày cũ hơn 7 ngày trước khi deploy có `officiallyReceivedCount` = 0 tới khi Quản trị hệ thống chạy tổng hợp lại (`POST /api/v1/analytics/jobs/rebuild`, IT_ADMIN).

**Danh sách Quản lý thủ tục sắp theo tên — `GET /api/v1/procedure-manager/procedures?sortBy=Title&isAscending=true` (M-12).** Nay sắp thẳng theo tên A→Z (hoặc Z→A), không còn tách thủ tục cấp xã/phường lên trước. Danh sách công khai `GET /api/v1/procedures` giữ ưu tiên cấp xã như cũ. Tên bắt đầu bằng dấu ngoặc, số hoặc ký hiệu đứng trước chữ cái.

**Trang xác minh QR — `GET /api/v1/public/applications/{id}/pdf-redirect` khi không có PDF (L-33).** Trang "Mã QR hợp lệ" có thêm dòng "Mã hồ sơ" (HS-…) trên dòng mã tham chiếu. QR cấp trước 28/11/2026 hiện "Chưa có" cho tới khi người nộp hoặc cán bộ mở lại hồ sơ đó một lần.

**Câu lỗi DocumentForm tiếng Việt (M-03).** Mã lỗi giữ nguyên, chỉ đổi `title`/`detail`. Ví dụ `document.file_not_uploaded`: "Biểu mẫu này chưa có tệp Word (DOCX)."; `document.template_not_found`: "Không tìm thấy biểu mẫu '{id}'."; `document.file_too_large`: "Tệp vượt quá dung lượng cho phép (10 MB)."; `document.blob_upload_failed`: "Không lưu được tệp lên hệ thống lưu trữ. Vui lòng thử lại sau."; `document.submission_not_owned`: "Bản khai này không thuộc tài khoản của bạn.". FE nên xử lý theo `code`, không so sánh chuỗi `detail`.

**Thông báo khi gửi tiền kiểm (L-11).** Tiêu đề thông báo cho công dân khi hồ sơ chuyển `SUBMITTED`: "Hồ sơ đã gửi tiền kiểm" (lần đầu) và "Hồ sơ đã gửi lại tiền kiểm" (sau khi bổ sung). Thông báo cũ giữ tiêu đề cũ.

**Mô tả vai trò (L-30).** `GET /api/v1/rbac/roles` trả mô tả tiếng Việt cho 5 vai trò sau khi chạy SQL; mô tả Admin đã tự sửa được giữ nguyên.

**Sức khỏe dịch vụ (M-15).** `GET /api/v1/system/health/services` và `/history` (Admin): dịch vụ đang khởi động được đo lại một lần (chờ tới 30 giây) trước khi ghi "Unhealthy", nên không còn báo "Gặp sự cố" chỉ vì dịch vụ đang ngủ. `responseTimeMs` của lần đó sẽ lớn (cộng cả hai lần đo).

**Đếm giấy tờ bắt buộc lệch giữa công dân và cán bộ (M-05).** Hai vai trò nhận cùng `checklists` và cùng `contents` từ API. FE phải đếm giống nhau ở hai màn: tử số = số mục `isRequired = true` có ít nhất một đơn hoặc giấy tờ trong `contents` (theo `checklistId`), mẫu số = số mục `isRequired = true` trong `checklists`.

**Triển khai (theo thứ tự):** chạy `docs/sql/iam-role-descriptions-vi.sql`, `docs/sql/documentform-qr-application-code.sql`, `docs/sql/workflow-application-case-name.sql`, `docs/sql/analytics-officially-received-metric.sql` trên DB tương ứng; rồi deploy IAM, Catalog, DocumentForm, Workflow, AnalyticsSystem. Thiếu cột thì dịch vụ mới trả 500 khi đọc bảng. Cấu hình mới (tùy chọn, có mặc định): `Analytics:IntradayCron`, `SystemHealth:RetryTimeoutSeconds`.

## Thời gian chờ AI — 02/12/2026 (AI-TIMEOUT-01)

Áp dụng cho `POST /api/v1/ai/chat/completions`, `POST /api/v1/ai-ocr/cccd/extract`, `POST /api/v1/ai-ocr/documents/verify`, `POST /api/v1/ai-ocr/applications/{id}/dossier-assist`. Request/response không đổi.

- **BE chờ Gemini tối đa 150 giây** (trước đây 85 giây). Quá hạn thì trả `504` với `code = ai.timeout`, thường khoảng giây 150. Gateway (`ai-ocr`) chờ 170 giây, nên request dài hơn 100 giây không còn bị gateway cắt.
- **FE đặt timeout client 180 giây** cho chat, CCCD, dossier-assist; 90 giây cho `documents/verify` là đủ, vì kiểm tra giấy tờ thường nhanh hơn, nhưng nếu muốn tránh hủy sớm thì dùng 180 giây như các API khác.
- Khi nhận `504 ai.timeout`, FE hiện "Trợ lý phản hồi quá lâu, vui lòng thử lại". Lượt gọi vẫn được tính vào hạn mức AI.
- Vận hành: nếu Container App AIOCR có đặt `Gemini__TotalTimeoutSeconds` thì đặt 150 hoặc xóa biến để dùng mặc định; giá trị trên 155 bị kẹp về 155.

## AI hỗ trợ người dân rà soát hồ sơ — 11/12/2026 (AI-CITIZEN-PRECHECK-01)

Nguyên tắc chung: AI **chỉ hỗ trợ**. Kết quả không phải kết quả tiền kiểm, không thay nhận xét cán bộ, không sửa hồ sơ, không chặn nút gửi. Mọi kết quả có trường `disclaimer`; FE luôn hiển thị câu này. FE không được hiển thị "Hợp lệ/Đạt/Đúng/Đủ điều kiện/Được duyệt" từ kết quả AI.

### POST `/api/v1/ai-ocr/applications/{applicationId}/citizen-assist` (mới)

- **Ai dùng:** người dân, chỉ với hồ sơ của chính mình, khi hồ sơ ở `DRAFT` hoặc `NEED_REVISION`. Cán bộ dùng `dossier-assist` như cũ.
- **Khi nào gọi:** người dân bấm "AI hỗ trợ rà soát cả hồ sơ" trước khi gửi tiền kiểm (hoặc trước khi gửi lại). Không tự gọi khi mở trang.
- **Body (tùy chọn):** `{ "includeSubmissions": true, "includeSupportingDocuments": true }`. Bỏ trống = xem cả tờ khai và giấy tờ. Cả hai `false` → 400 `ai.invalid_input`.
- **Cách làm:** BE đọc hồ sơ bằng token của người dân (`GET /api/v1/applications/{id}`, `GET /api/v1/applications/{id}/contents`, tải tờ khai qua `api/v1/citizen/submissions/{id}/download-docx`, giấy tờ qua `api/v1/supporting-documents/{id}/download`). Giới hạn giống `dossier-assist`: tối đa 8 tệp, 5 tệp ảnh/PDF, tổng 12 MiB ảnh/PDF, 60.000 ký tự chữ, mỗi tệp ≤ 8 MiB. Tệp vượt giới hạn hoặc chưa có trong kho thì nằm trong `files` với `analyzed=false` và `skipReason`.
- **200:**

```jsonc
{
  "applicationId": "…", "analyzedAt": "…", "applicationStatus": "DRAFT", "model": "…",
  "overall": "NO_POINTS_FOUND | HAS_POINTS_TO_REVIEW | NOT_ENOUGH_DATA",
  "summary": "AI hỗ trợ đã xem 4 tệp và thấy 2 điểm bạn nên xem lại.",
  "items": [ // mỗi mục checklist một phần tử; checklistId = null là "Tệp chưa gắn mục giấy tờ"
    { "checklistId": "…", "title": "Bản sao CCCD", "required": true,
      "files": [{ "kind": "SUPPORTING_DOCUMENT", "id": "…", "fileName": "cccd.jpg", "analyzed": true, "skipReason": null }],
      "points": [{ "severity": "SHOULD_REVIEW", "message": "Ảnh mặt sau bị lóa.", "howToFix": "Chụp lại nơi đủ sáng." }] }
  ],
  "generalPoints": [{ "severity": "INFO", "message": "…", "howToFix": null }],
  "crossChecks": [{ "field": "Số định danh", "valueInForm": "0012…890", "valueInDocument": "0012…890", "sourceDocument": "cccd.jpg", "result": "MATCH", "note": null }],
  "missingRequired": ["Giấy chứng sinh"],
  "disclaimer": "Kết quả do AI tạo ra chỉ mang tính hỗ trợ, không phải kết quả tiền kiểm hay quyết định của cán bộ. Bạn tự kiểm tra lại trước khi gửi.",
  "cached": false
}
```

  - `overall = NO_POINTS_FOUND` hiển thị "AI chưa thấy điểm cần xem lại"; `HAS_POINTS_TO_REVIEW` → "AI gợi ý bạn xem lại"; `NOT_ENOUGH_DATA` → "AI chưa đủ dữ liệu để hỗ trợ".
  - BE luôn thêm vào `missingRequired` các mục bắt buộc chưa có tệp phân tích được, và không trả `NO_POINTS_FOUND` khi còn mục thiếu, còn `MISMATCH` hoặc điểm `SHOULD_REVIEW`.
  - Dãy số từ 9 chữ số trở lên (số định danh, số giấy tờ, số điện thoại) được che: giữ 4 số đầu, 3 số cuối.
  - `cached = true`: tệp và hồ sơ chưa đổi so với lần rà soát trước (trong 24 giờ), BE trả lại kết quả cũ, **không tốn lượt**.
- **Lỗi thường gặp:**
  - 403 `ai.not_application_owner` hoặc 404 `ai.document_access_failed`: không phải hồ sơ của người gọi.
  - 409 `ai.application_not_editable`: hồ sơ đã gửi/đang kiểm tra. FE ẩn nút khi trạng thái khác `DRAFT`/`NEED_REVISION`.
  - 422 `ai.dossier_empty`: chưa có tệp nào để xem.
  - 429 `ai.feature_quota_exceeded`: hết **3 lượt rà soát/ngày/người** (`Assistant:DailyCitizenAssistPerUser`). Lượt này **không trừ** vào 30 lượt chung của chat/CCCD/kiểm giấy tờ. 429 `ai.daily_limit_reached`: hết trần toàn hệ thống.
  - 504 `ai.timeout`: AI chậm (tối đa 150 giây). FE đặt timeout 180 giây, cho thử lại thủ công, không tự gọi lại.

### POST `/api/v1/ai-ocr/documents/verify` (thay đổi, tương thích ngược)

- Nhận thêm **giấy tờ Word (DOCX)**: BE trích chữ và gửi cho AI (trước đây trả 415). DOCX không có chữ → 422 `ai.docx_empty`.
- Response thêm: `howToFix: string[]` (gợi ý khắc phục), `disclaimer: string`, `cached: boolean`. Giữ `isValid` để không vỡ FE cũ, nhưng FE hiển thị `isValid=true` là **"AI chưa thấy điểm cần xem lại"**, `false` là **"AI gợi ý bạn xem lại"**.
- AI được gửi thêm yêu cầu kèm theo của mục (bản chính/bản sao, số lượng, điều kiện, ghi chú) để đối chiếu.
- **Người dân (chủ hồ sơ)** chỉ gọi được khi hồ sơ ở `DRAFT`/`NEED_REVISION`; khác → 409 `ai.application_not_editable`. Cán bộ không bị giới hạn này.
- Kết quả của cùng tệp (cùng nội dung, cùng mục) được giữ 24 giờ trong bộ nhớ: gọi lại trả `cached=true`, không tốn lượt.
- Báo cáo `GET /api/v1/ai/knowledge/usage` có thêm `dailyCitizenAssistPerUser`; thao tác rà soát của người dân ghi log với `operation = CITIZEN_ASSIST`.

**Triển khai:** chỉ deploy AIOCR; không migration, không SQL, không sửa gateway (route `/api/v1/ai-ocr/**` đã có). Cấu hình tùy chọn `Assistant__DailyCitizenAssistPerUser` (mặc định 3, 0 = không giới hạn riêng).

## AI hỗ trợ điền từng dòng tờ khai — 11/12/2026 (AI-FORM-LINE-01)

### POST `/api/v1/ai-ocr/form-lines/assist` (mới)

- **Mục đích:** như cán bộ một cửa đứng cạnh chỉ từng dòng. Người dân đang điền tờ khai trực tuyến (`DocxOnlineEditor`), đặt con trỏ vào một dòng chưa hiểu, bấm **"AI hỗ trợ dòng này"**. AI chỉ giải thích dòng đó: hỏi gì, ghi gì, lấy thông tin ở giấy tờ nào, ví dụ (dữ liệu giả), lỗi hay gặp, khi nào nên hỏi cán bộ. Người dân hỏi tiếp được về dòng đó.
- **Ai dùng:** người dân, chủ hồ sơ, hồ sơ ở `DRAFT`/`NEED_REVISION`. Màn cán bộ và chế độ chỉ xem không có nút.
- **Body:**

```jsonc
{
  "applicationId": "…", "checklistId": "…",   // mục giấy tờ có mẫu tờ khai
  "templateId": "…",                         // formTemplateId của mục (hoặc của một phần tử trong forms[])
  "lineKey": "1A2B3C4D",                     // paraId của đoạn trong editor; bỏ trống nếu editor không có
  "lineText": "Nơi cư trú: ……",              // chữ hiện tại của dòng, 1–500 ký tự
  "conversation": [ { "role": "user|assistant", "content": "…" } ],  // các lượt trước của CÙNG dòng, tối đa 6; rỗng ở lần bấm đầu
  "question": null                           // null ở lần bấm đầu; hỏi tiếp thì 1–1000 ký tự
}
```

- **Cách BE tìm dòng:** tải **phôi mẫu gốc** (`api/v1/public/form-templates/{templateId}/download-docx`), tách các đoạn có chữ kèm `w14:paraId`. Khớp `lineKey` với `paraId` (không phân biệt hoa thường); không có/không khớp thì so chữ: nguyên dòng → nhãn trước dấu `:` → dòng mẫu là phần đầu của dòng đang hỏi. Khớp được thì AI nhận **dòng mẫu gốc**, tiêu đề phần, 3 dòng trước và 3 dòng sau trong mẫu; BE **không gửi** chữ người dân đã điền ở dòng đó hay các dòng khác. Không khớp thì AI nhận `lineText` (đánh dấu là dữ liệu không tin cậy) và `matchedTemplateLine = false`.
- **Nguồn kiến thức:** khi `Knowledge:RagEnabled = true`, BE tìm nguồn theo tên thủ tục + nhãn dòng + câu hỏi, chỉ giữ nguồn của đúng thủ tục và nguồn chung (tối đa 5). RAG tắt thì AI chỉ giải thích theo chữ của mẫu, không nêu phí/thời hạn/quy định, `grounded = false`.
- **200:**

```jsonc
{
  "lineText": "Nơi cư trú: ……", "matchedTemplateLine": true,
  "answer": "Dòng này hỏi địa chỉ nơi bạn đang sinh sống…",
  "howToWrite": ["Ghi theo thứ tự số nhà, đường, phường, tỉnh/thành phố."],
  "example": "Số 12, đường Trần Phú, phường A, thành phố B",   // dữ liệu giả; có thể null
  "commonMistakes": ["Ghi quê quán thay cho nơi cư trú."],
  "lookAt": ["Căn cước", "Thông tin cư trú trên VNeID"],
  "askOfficerWhen": "Nếu bạn chưa đăng ký tạm trú, hãy hỏi cán bộ một cửa.",  // có thể null
  "suggestedQuestions": ["Tôi ở trọ thì ghi thế nào?"],   // 0–3
  "citations": [{ "index": 1, "documentId": "…", "title": "…", "sourceType": "PROCEDURE", "procedureId": "…", "chunkId": "…", "heading": "…", "score": 0.71 }],
  "grounded": true,
  "disclaimer": "Gợi ý do AI tạo ra chỉ mang tính hỗ trợ cho dòng bạn hỏi. Bạn tự quyết định nội dung điền và chịu trách nhiệm về thông tin khai.",
  "cached": false
}
```

  - `cached = true`: lần bấm đầu của cùng dòng mẫu (cùng mẫu, cùng nội dung tệp mẫu, cùng thủ tục/trường hợp) đã có người hỏi trong 7 ngày; trả lại kết quả, **không tốn lượt**. Hỏi tiếp không bao giờ dùng cache.
- **FE giữ hội thoại** theo `lineKey` (hoặc chữ dòng) trong phiên mở editor và gửi lại `conversation` mỗi lượt; BE không lưu câu hỏi, câu trả lời hay `lineText`.
- **Lỗi:** 400 `ai.invalid_input` (thiếu id, `lineText` rỗng/quá dài, `lineKey` không phải hex, quá 6 lượt, hỏi tiếp mà `question` rỗng, role sai); 403 `ai.not_application_owner`; 404 `ai.checklist_not_found`, `ai.template_not_in_checklist`, `ai.template_not_found`; 409 `ai.application_not_editable`; 422 `ai.template_unreadable`; 429 `ai.feature_quota_exceeded` (hết **20 lượt/ngày/người**, `Assistant:DailyFormLineAssistPerUser`, không trừ lượt chat) hoặc `ai.daily_limit_reached`; 502 `ai.invalid_response`; 504 `ai.timeout`.
- Báo cáo `GET /api/v1/ai/knowledge/usage` thêm `dailyFormLineAssistPerUser`; log thao tác `FORM_LINE_ASSIST`.

**Triển khai:** chỉ deploy AIOCR; không migration, không sửa gateway. Cấu hình tùy chọn `Assistant__DailyFormLineAssistPerUser` (mặc định 20).

## Sửa AI rà soát hồ sơ trả lời sai loại giấy tờ — 11/12/2026 (AI-DOSSIER-GUARD-01, AI-REVIEW-STABLE-01)

Áp dụng cho `POST /api/v1/ai-ocr/applications/{id}/dossier-assist` (cán bộ) và `POST /api/v1/ai-ocr/applications/{id}/citizen-assist` (người dân). **Không đổi hợp đồng JSON**; chỉ đổi nội dung kết quả.

- **Trước đây:** tệp Word là tờ khai đã điền, tải vào mục "Bản gốc Giấy chứng nhận", bị AI coi là Giấy chứng nhận. AI lấy họ tên trong đó để đối chiếu với tờ khai rồi kết luận `NO_ISSUES_FOUND`, hoặc nói mục đó "thiếu" dù đã có tệp. Bấm lại có thể ra kết luận ngược lại.
- **Bây giờ:**
  - AI được báo mục nào là **tờ khai theo mẫu**, mục nào là **giấy tờ cần ảnh/bản scan**, và yêu cầu bản chính/bản sao của từng mục (cán bộ trước đây không nhận yêu cầu này).
  - Prompt cán bộ: kiểm loại giấy tờ của từng tệp so với mục; chỉ trích `extractedFields` từ tờ khai; trường tờ khai bỏ trống ghi vào `issues`; chỉ đối chiếu với giấy tờ đúng loại, không đối chiếu tờ khai với tờ khai.
  - **Kiểm tra cứng của BE** (không phụ thuộc AI): tệp DOCX gắn vào mục giấy tờ mà nội dung giống tờ khai của hồ sơ (cùng "Mẫu số …" hoặc ≥ 80% nhãn dòng trùng) thì:
    - cán bộ: thêm `issues` "Tệp "…" ở mục "…" có nội dung giống tờ khai "…", cần kiểm tra lại loại giấy tờ."; bỏ mọi `crossChecks`/`extractedFields` lấy nguồn từ tệp đó; kết luận luôn `NEEDS_ATTENTION`;
    - người dân: thêm điểm `SHOULD_REVIEW` vào đúng `items[]` của mục đó; bỏ `crossChecks` lấy từ tệp đó; không bao giờ `NO_POINTS_FOUND`.
  - AI ghi một mục là "thiếu" trong khi mục đó đã có tệp được phân tích → BE chuyển thành "đã có tệp nhưng AI không thấy đúng loại giấy tờ yêu cầu" (cán bộ: `issues`; người dân: điểm của mục).
  - Rà soát hồ sơ (cán bộ, người dân) và `documents/verify` gửi `temperature` thấp (mặc định 0.2) để kết quả ổn định hơn; chat và form-line giữ mặc định. Có thể dùng model riêng qua `Gemini:ReviewModel` (rỗng = dùng `Gemini:Model`); trường `model` trong kết quả là model thực dùng.
- **Lưu ý FE:** kết quả `citizen-assist` đã lưu cache trước khi deploy còn tối đa 24 giờ (mất khi AIOCR khởi động lại, deploy là khởi động lại). AI vẫn có thể sai với ảnh chụp sai loại giấy tờ; BE chỉ chặn cứng trường hợp DOCX trùng tờ khai.

**Triển khai:** chỉ AIOCR; không migration, không sửa gateway. Cấu hình tùy chọn: `Gemini__ReviewTemperature` (mặc định 0.2, âm = không gửi), `Gemini__ReviewModel` (mặc định rỗng; đổi model phải được chủ dự án cho phép).

## Admin toàn quyền các con số hệ thống — 12/12/2026 (SYS-SETTINGS-01)

**Mục đích:** IT_ADMIN sửa các con số vận hành (hạn mức AI, hạn tiền kiểm, giờ làm, dung lượng tệp, đăng nhập, lưu trữ…) ngay trên giao diện, không cần sửa code hay khởi động lại. Danh sách khóa cố định trong `SettingCatalog` (thư viện `WardMate.RuntimeSettings`); khóa ngoài danh sách trả 404. Mỗi lần sửa ghi nhật ký (`/api/v1/system/audit-logs`).

**Ai dùng:** chỉ `IT_ADMIN` (qua gateway `/api/v1/system/**`, dịch vụ AnalyticsSystem). Cần `SystemAdministration:Enabled = true`, nếu không trả 503 `system.administration_disabled`.

### GET `/api/v1/system/settings` (mở rộng)

Trả **toàn bộ** khóa trong danh mục (trước đây chỉ `analytics.lookbackDays`). Mỗi phần tử:

```jsonc
{ "key": "deadline.workingMinutes", "value": 2700, "version": 0, "updatedBy": null, "updatedAtUtc": null,
  "group": "DEADLINE",            // AI | DEADLINE | SYSTEM — để FE chia tab
  "service": "APPLICATION_WORKFLOW",
  "label": "Thời hạn tiền kiểm", "unit": "phút làm việc", "min": 60, "max": 100000, "defaultValue": 2700,
  "description": "Mặc định 2700 phút = 45 giờ làm việc. Chỉ áp dụng cho hồ sơ gửi tiền kiểm sau lúc sửa.",
  "isDefault": true }             // true = Admin chưa đặt; dịch vụ đang dùng cấu hình riêng hoặc mặc định
```

- Khi `isDefault = true`, `value` là mặc định của danh mục (riêng khóa của AnalyticsSystem là giá trị cấu hình thật). Nếu đội vận hành từng đặt biến môi trường cũ cho dịch vụ khác (ví dụ `Assistant__DailyCitizenAssistPerUser`), dịch vụ đó vẫn dùng biến môi trường cho tới khi Admin đặt giá trị.
- `GET /api/v1/system/settings/{key}` trả một phần tử như trên.

### PUT `/api/v1/system/settings/{key}` (mở rộng)

Body `{ "value": 3600, "expectedVersion": 0, "reason": "Tăng hạn tiền kiểm cho đợt cao điểm" }`.
- `value` phải trong `[min, max]` của khóa; `deadline.dayStartMinute` phải nhỏ hơn `deadline.dayEndMinute` (so với giá trị hiện hành của khóa kia). Sai → 400 `system.invalid_setting`, `detail` nói rõ khoảng hợp lệ.
- `expectedVersion` = `version` vừa đọc (0 nếu `isDefault`). Lệch → 409 `system.setting_conflict`: đọc lại rồi sửa.
- `reason` 3–500 ký tự.
- 200 trả phần tử mới (`isDefault = false`, `version` tăng 1).

### POST `/api/v1/system/settings/{key}/reset` (mới)

Body `{ "expectedVersion": 3, "reason": "Quay về mặc định" }`. Xóa giá trị Admin đã đặt; dịch vụ quay về cấu hình cũ/mặc định. Ghi nhật ký `system.setting.reset`. 200 trả phần tử với `isDefault = true`, `version = 0`. Lỗi như PUT.

### Khi nào có hiệu lực

- Các dịch vụ đọc lại giá trị mỗi `RuntimeSettings:RefreshSeconds` (mặc định 30 giây). Không cần khởi động lại.
- **Thời hạn tiền kiểm, giờ làm, ngày làm, tạm dừng khi chờ bổ sung:** chỉ hồ sơ **gửi tiền kiểm sau lúc sửa**; hồ sơ đang chạy giữ hạn đã chụp lúc gửi (đúng quy tắc snapshot).
- **Thời hạn phiên đăng nhập:** chỉ token cấp sau lúc sửa.
- **Dung lượng tệp:** trần cứng 20 MB (giới hạn request/ingress); Admin chỉ chỉnh trong khoảng danh mục cho phép.

### Danh mục khóa (đợt 1)

| Nhóm | Khóa | Mặc định | Khoảng |
|---|---|---|---|
| AI | `ai.dailyRequestsPerUser` | 30 | 0–10000 |
| AI | `ai.dailyRequestsTotal` | 500 | 0–1000000 |
| AI | `ai.dailyGuestRequestsTotal` / `ai.dailyGuestRequestsPerIp` | 200 / 10 | 0–1000000 / 0–10000 |
| AI | `ai.guestRequestsPerMinute` | 5 | 1–60 |
| AI | `ai.dailyCitizenAssistPerUser` / `ai.dailyFormLineAssistPerUser` | 3 / 20 | 0–1000 |
| AI | `ai.maxOutputTokens` | 4096 | 256–8192 |
| AI | `ai.reviewTemperaturePercent` | 20 (= 0.2) | -1–200 (-1 = không gửi) |
| AI | `ai.ragTopK` / `ai.ragMinScorePercent` | 5 / 55 | 1–10 / 0–100 |
| AI | `ai.knowledgePdfMaxMb` | 10 | 1–20 |
| DEADLINE | `deadline.workingMinutes` | 2700 (45 giờ) | 60–100000 |
| DEADLINE | `deadline.dayStartMinute` / `deadline.dayEndMinute` | 450 (07:30) / 990 (16:30) | 0–1439 / 1–1440 |
| DEADLINE | `deadline.workingDaysMask` | 31 (Thứ Hai–Thứ Sáu) | 1–127 (T2=1, T3=2, T4=4, T5=8, T6=16, T7=32, CN=64) |
| DEADLINE | `deadline.pauseOnRevision` | 1 | 0–1 |
| SYSTEM | `file.supportingDocumentMaxMb` / `file.docxMaxMb` | 20 / 20 | 1–20 |
| SYSTEM | `file.avatarMaxMb` / `file.leaveAttachmentMaxMb` | 10 / 10 | 1–20 |
| SYSTEM | `login.maxFailures` / `login.windowMinutes` / `login.requestsPerMinutePerIp` | 10 / 15 / 30 | 3–100 / 1–1440 / 5–1000 |
| SYSTEM | `auth.accessTokenMinutes` / `auth.refreshTokenDays` | 15 / 7 | 1–60 / 1–30 |
| SYSTEM | `public.formsRequestsPerMinutePerIp` / `public.qrRequestsPerMinutePerIp` | 60 / 30 | 5–1000 |
| SYSTEM | `analytics.lookbackDays` | 7 | 1–366 |
| SYSTEM | `system.healthIntervalSeconds` | 300 | 30–3600 |
| SYSTEM | `system.healthRetentionDays` / `system.backupRetentionDays` | 30 / 30 | 1–3650 |
| SYSTEM | `system.accountSecurityRetentionDays` | 30 | 2–365 |

**Không có trong danh mục (giữ trong code):** độ dài cột DB, giới hạn kỹ thuật của Gemini (tệp gửi AI, số tệp/hồ sơ), chuỗi timeout AI-TIMEOUT-01, cỡ đoạn kiến thức, ca trực (8 giờ/ngày, 48 giờ/tuần).

**Thay đổi phụ:** `GET .../leave-drafts/settings` trả `maxDocxBytes` theo `file.leaveAttachmentMaxMb`. Lỗi 413 PDF kiến thức nêu đúng số MB hiện hành. Lỗi ảnh đại diện quá lớn đổi thành "Ảnh vượt dung lượng tối đa cho phép.".

**Nội bộ (không qua gateway):** `GET /internal/v1/system/settings` trên AnalyticsSystem, header `X-Analytics-Key` = `Analytics:ServiceKey`; trả `[{ "key", "value" }]` các khóa Admin đã đặt.

## Làm rõ số liệu sử dụng trợ lý AI — 13/12/2026 (AI-USAGE-STATS-01)

**Mục đích:** báo cáo `GET /api/v1/ai/knowledge/usage` trước đây chỉ có số lượt theo ngày, nên dễ hiểu nhầm "500 lượt" là "500 người". Nay có thêm khối `summary`: tách **tổng lượt sử dụng** và **số người dùng duy nhất**, ghi rõ **nguồn dữ liệu** và **kỳ thống kê**. Các trường cũ giữ nguyên.

- **Ai dùng, gọi thế nào:** không đổi (PROCEDURE_MANAGER/IT_ADMIN có `knowledge.manage`; `from`/`to` theo ngày giờ Việt Nam, mặc định 7 ngày gần nhất, tối đa 93 ngày).
- **200 thêm `summary`:**

```jsonc
"summary": {
  "from": "2026-12-01", "to": "2026-12-07", "days": 7,
  "timeZone": "UTC+07:00 (giờ Việt Nam)",
  "periodStartUtc": "2026-11-30T17:00:00Z", "periodEndUtc": "2026-12-07T17:00:00Z",   // [start, end)
  "dataSource": "Nhật ký gọi AI của dịch vụ AIOCR (bảng ai_request_logs)...",
  "generatedAtUtc": "...",
  "totalRequests": 128, "success": 120, "failed": 8, "rejected": 5,
  "uniqueUsers": 23, "signedInRequests": 110, "guestRequests": 18,
  "chatRequests": 90, "chatUniqueUsers": 17,
  "byOperation": [{ "operation": "CITIZEN_ASSIST", "label": "Người dân nhờ AI rà soát hồ sơ", "requests": 12, "success": 11, "failed": 1, "rejected": 2, "uniqueUsers": 6, "guestRequests": 0 }],
  "byDate": [{ "date": "2026-12-01", "requests": 20, "uniqueUsers": 7, "guestRequests": 3, "rejected": 0 }],
  "definitions": [{ "field": "uniqueUsers", "meaning": "..." }]
}
```

- **Cách tính (cũng trả trong `definitions` để FE hiện chú thích):**
  - `totalRequests` = số lần AI thực sự được gọi (thành công + lỗi). Một người hỏi 5 lần tính 5.
  - `uniqueUsers` = số tài khoản đã đăng nhập khác nhau có ít nhất 1 lượt (thành công hoặc lỗi). Một người hỏi 5 lần tính 1.
  - `guestRequests` = lượt của khách chưa đăng nhập (chatbot công khai). Không lưu IP nên **không có số khách duy nhất**.
  - `rejected` = lượt bị từ chối vì hết hạn mức; không gọi AI, không nằm trong `totalRequests` và `uniqueUsers`.
  - `chatRequests`/`chatUniqueUsers` = riêng trợ lý hỏi đáp (CHAT + CHAT_RAG).
  - Chỉ tính chức năng người dùng bấm (CHAT, CHAT_RAG, CCCD_EXTRACT, DOCUMENT_VERIFY, DOSSIER_ASSIST, CITIZEN_ASSIST, FORM_LINE_ASSIST); lượt tạo vector kho kiến thức không tính.
  - **Không cộng `uniqueUsers` của các ngày hoặc các chức năng lại**: một người dùng 3 ngày xuất hiện ở cả 3 ngày nhưng chỉ tính 1 lần cho cả kỳ.
- **Lỗi:** như cũ. **Không migration**: dùng bảng `ai_request_logs` có sẵn (đã có cột `UserId`).
- **Dùng sai thường gặp:** lấy `days[].success` cộng lại rồi gọi là "số người dùng" → sai; dùng `summary.uniqueUsers`. So kỳ này với kỳ khác có độ dài khác nhau → so theo `days`.

## Thêm nhận xét từ gợi ý AI và theo dõi hồ sơ trễ hạn — 13/12/2026 (AI-REVIEW-COMMENT-01, DEADLINE-OUTCOME-01)

### 1. `POST /api/v1/ai-ocr/applications/{applicationId}/dossier-assist` thêm `findings`

**Mục đích:** để cán bộ bấm "Thêm vào nhận xét" ngay cạnh từng thiếu sót AI tìm ra, không phải gõ lại. Các trường cũ (`missingItems`, `issues`, `suggestedComment`…) giữ nguyên.

```jsonc
"findings": [
  { "id": "F1", "kind": "ISSUE",            // MISSING | ISSUE | MISMATCH
    "message": "Chưa có Giấy chứng sinh.",   // câu ngắn cho cán bộ
    "suggestedComment": "Đề nghị Ông/Bà bổ sung Giấy chứng sinh.",  // câu gửi người dân, cán bộ sửa được trước khi thêm
    "targetType": "CHECKLIST_ITEM", "targetId": "<mã mục checklist>", "targetLabel": "Giấy chứng sinh" },
  { "id": "F2", "kind": "ISSUE", "message": "Ngày sinh ghi sai định dạng.", "suggestedComment": "...",
    "targetType": null, "targetId": null, "targetLabel": null }   // điểm chung: cán bộ tự chọn mục trước khi thêm
]
```

- BE chỉ gắn `targetId` khi khớp **tên mục checklist thật** của hồ sơ (AI trả tên mục; BE đối chiếu). Không khớp → `targetType = null`, không đoán.
- Kiểm tra cứng "tệp giống tờ khai nộp vào mục giấy tờ" (AI-DOSSIER-GUARD-01) luôn có một phát hiện gắn đúng mục đó.
- Nếu AI không trả `findings`, BE dựng từ `missingItems`, `issues` và đối chiếu `MISMATCH` (theo tệp nguồn).
- Tối đa 50 phát hiện; `suggestedComment` tối đa 2000 ký tự.

### 2. Nhận xét có nguồn `source` và thêm nhiều nhận xét một lần

- `POST /api/v1/officer/applications/{id}/comments`: body thêm trường tùy chọn `"source": "AI_SUGGESTION"` (mặc định `OFFICER`). Giá trị khác → 400 `workflow.validation`.
- **Mới** `POST /api/v1/officer/applications/{id}/comments/batch` (cán bộ đang thụ lý, quyền `workflow.comments.write`):

```json
{ "comments": [
  { "versionNumber": 2, "targetType": "CHECKLIST_ITEM", "targetId": "<id>", "fieldLabel": "Giấy chứng sinh",
    "commentText": "Đề nghị Ông/Bà bổ sung Giấy chứng sinh.", "source": "AI_SUGGESTION" } ] }
```

  - 1–20 nhận xét; **tất cả hoặc không gì cả**: một mục sai (mục không còn trong phiên bản, sai phiên bản) thì không thêm mục nào.
  - 200 trả `ReviewResultDto` như API một nhận xét. Lỗi giống API một nhận xét: 400 `application.invalid_target` (nêu tên mục sai), 403 `application.forbidden`, 409 `application.invalid_status` (chỉ khi `UNDER_REVIEW`), 409 `application.version_conflict`.
- `GET .../comments` và `diff`: mỗi nhận xét có thêm `source`. FE hiện nhãn nhỏ "Từ gợi ý AI" cho `AI_SUGGESTION`. Người dân vẫn thấy nhận xét như bình thường; cán bộ là người gửi và chịu trách nhiệm.
- **Không** có chuyện AI tự thêm nhận xét: chỉ cán bộ bấm mới thêm.

### 3. Kết quả hạn tiền kiểm của từng hồ sơ (`deadlineOutcome`)

**Vấn đề cũ:** hồ sơ quá hạn mà cán bộ vẫn xử lý xong thì trạng thái đổi sang `DOCUMENTS_READY`/`OFFICIALLY_RECEIVED`, danh sách và bộ lọc `overdue=true` (chỉ hồ sơ đang mở) không còn cho thấy hồ sơ đã trễ.

**Nay:** hạn (`dueAtUtc`) vốn được đóng băng khi hồ sơ sẵn sàng, nên BE tính được kết quả cho mọi hồ sơ, kể cả hồ sơ cũ, không cần migration dữ liệu:

| `deadlineOutcome` | Nghĩa |
|---|---|
| `ON_TIME` | Sẵn sàng trước hoặc đúng hạn |
| `LATE` | Sẵn sàng **sau hạn** (đã xử lý xong nhưng trễ) |
| `OVERDUE` | Đang xử lý và đã quá hạn (tạm dừng bắt đầu sau hạn vẫn tính quá hạn) |
| `PENDING` | Đang xử lý, chưa tới hạn |
| `CLOSED` | Dừng (hủy/rút…) khi chưa sẵn sàng |
| `UNKNOWN` | Hồ sơ cũ thiếu căn cứ hạn |
| `NOT_APPLICABLE` | Không áp dụng hạn |

- Có trong: danh sách `GET /api/v1/officer/applications`, `GET /api/v1/officer/applications/pending`, danh sách hồ sơ của người dân, và chi tiết hồ sơ. Chi tiết có thêm `lateWorkingMinutes` (số phút làm việc bị trễ theo lịch đã chụp vào hồ sơ; không trừ ngày đóng cửa riêng của phường; null nếu không trễ).
- **Bộ lọc mới** `deadlineOutcome` trên hai API danh sách của cán bộ/Manager, nhiều giá trị cách dấu phẩy:
  - `?deadlineOutcome=LATE` → hồ sơ đã xong nhưng trễ.
  - `?deadlineOutcome=LATE,OVERDUE` → mọi hồ sơ **từng hoặc đang** quá hạn.
  - Giá trị sai (ví dụ `TRE`) → danh sách rỗng, không bỏ qua lặng lẽ.
  - `overdue=true` cũ giữ nguyên nghĩa (= `OVERDUE`).
- **Lịch sử:** khi cán bộ xác nhận sẵn sàng sau hạn, dòng lịch sử `DOCUMENTS_READY` có thêm câu "Xác nhận sau hạn tiền kiểm (dd/MM/yyyy HH:mm), trễ X giờ Y phút làm việc." và `deadlineHistory` có sự kiện `COMPLETED_LATE`. Chỉ áp dụng cho lần xác nhận từ nay; hồ sơ cũ vẫn có `deadlineOutcome = LATE` nhưng lịch sử không được viết lại.
- **Không chặn** cán bộ xử lý hồ sơ đã quá hạn (người dân vẫn cần giấy tờ).
- **Analytics:** con số "hoàn thành trễ" (`completedLate`) đã có từ trước và cùng quy tắc; để xem danh sách hồ sơ trễ, FE gọi danh sách cán bộ với `deadlineOutcome=LATE` (thêm `procedureId`, `assignee` để lọc theo thủ tục/cán bộ).

**Triển khai:** Workflow cần migration `20261213151032_CommentSource` (thêm cột `source` vào `application_comments`, mặc định `OFFICER`). AIOCR không migration.

## Xếp lịch làm việc hàng loạt theo tháng (`BULK-SCHEDULE-1214`) — 14/12/2026

### `POST /api/v1/staffing/schedules/bulk-assign`

- **Mục đích:** Cho phép Manager xếp tự động 2 ca làm mỗi ngày cho cả tháng theo năm, tùy chỉnh giờ của từng ca và áp dụng cho toàn bộ cán bộ trong phường hoặc danh sách cán bộ được chọn; chỉ điền thêm vào các ngày còn trống, giữ nguyên lịch chính thức và bản nháp hiện có.
- **Ai dùng:** Chỉ `MANAGER` có quyền `workflow.staffing.manage` (phạm vi đúng phường `WardCode` của mình).
- **Khi nào & cách gọi:**
  - **Bước xem trước (trên modal trước khi lưu):** gọi với `"saveDraft": false` mỗi khi Manager đổi tháng/năm, đổi giờ 2 ca hoặc thay đổi danh sách cán bộ để nhận bảng thống kê từng người (`addedDays`, `addedShifts`, `skippedDays`, `statusText`) và `baseFingerprint` / `currentDraftVersion`.
  - **Bước lưu bản nháp (bấm "Lưu bản nháp"):** gọi lại endpoint này với `"saveDraft": true`, truyền `expectedVersion` (bằng `currentDraftVersion` nhận từ preview/month) và tùy chọn `baseFingerprint`. Sau khi lưu thành công `DRAFT`, Manager gọi tiếp `POST /api/v1/staffing/schedules/{month}/publish` để công bố chính thức.
  - **Chọn cán bộ:** mặc định `applyToAllOfficers: true` (hoặc bỏ trống cả `applyToAllOfficers` và `officerIds`) sẽ tự động lấy tất cả cán bộ `FRONT_DESK_OFFICER` đang hoạt động (`IsActive = true`, không phải `MANAGER`) thuộc phường từ IAM. Khi muốn chọn một số cán bộ cụ thể, truyền `"applyToAllOfficers": false` kèm `"officerIds": ["uuid-1", "uuid-2"]`.
- **Body mẫu:**
  ```json
  {
    "year": 2026,
    "month": 12,
    "shifts": [
      { "start": "07:30", "end": "11:30" },
      { "start": "13:00", "end": "17:00" }
    ],
    "daysOfWeek": [1, 2, 3, 4, 5],
    "applyToAllOfficers": true,
    "officerIds": [],
    "saveDraft": false,
    "expectedVersion": 0,
    "baseFingerprint": "HEX_SHA256...",
    "reason": "Xếp lịch hàng loạt tháng 12/2026"
  }
  ```
  - `daysOfWeek` dùng giá trị `DayOfWeek` của .NET (`0` = Chủ nhật, `1..6` = Thứ Hai..Thứ Bảy); bỏ trống mặc định `[1, 2, 3, 4, 5]` (Thứ Hai–Thứ Sáu).
  - `reason` không bắt buộc; nếu bỏ trống khi `saveDraft: true` hệ thống tự gán `"Xếp lịch hàng loạt tháng MM/yyyy"`.
- **Kết quả thành công `200 OK`:**
  ```json
  {
    "month": "2026-12-01",
    "baseFingerprint": "...",
    "currentDraftVersion": 1,
    "totalAddedDays": 22,
    "totalAddedShifts": 44,
    "officerSummaries": [
      {
        "officerId": "uuid",
        "fullName": "Nguyen Van A",
        "addedDays": 22,
        "addedShifts": 44,
        "skippedDays": 0,
        "statusText": "Đã xếp 22 ngày (44 ca)"
      }
    ],
    "slots": [],
    "closures": ["2026-12-25"],
    "draft": null
  }
  ```
  - Khi `saveDraft: true`, trường `draft` chứa đối tượng `MonthlyRevisionView` đã lưu (`status = "DRAFT"`).
  - Ngày đã có ca (trong lịch chính thức hoặc bản `DRAFT` khớp `baseFingerprint` hiện tại), ngày trùng đơn nghỉ phép đã duyệt (`APPROVED`), ngày đóng cửa (`CalendarClosures`), ngày quá khứ hoặc ngày khiến tổng tuần Thứ Hai–Chủ Nhật (`UTC+07:00`) vượt `48 giờ` sẽ được tự động bỏ qua (tăng `skippedDays`, hiển thị lý do ở `statusText` như `"Không thêm: đã có lịch hoặc nghỉ"` hoặc `"Không thêm: đã đủ 48 giờ/tuần"`).
- **Lỗi thường gặp & cách khắc phục:**
  - `400 schedule.invalid_month` / `invalid_shifts` / `invalid_shift_time` / `shift_overlap` / `daily_hours_exceeded` / `invalid_days` / `no_officers_selected` / `invalid_officers` / `batch_limit`: kiểm tra năm (`2000–2099`), tháng (`1–12`), đúng 2 ca không chồng chéo trong ngày và tổng thời lượng 2 ca không quá `8 giờ` (từ 16/12/2026), chọn ít nhất 1 cán bộ khi `applyToAllOfficers = false`, tổng số ca trong tháng `<= 2000`.
  - `403 schedule.forbidden`: người dùng không phải `MANAGER` hoặc thiếu `workflow.staffing.manage`.
  - `409 schedule.changed` / `schedule.no_slots_added` / `schedule.conflicts`: lịch chính thức hoặc `DRAFT` đã thay đổi (tải lại tháng/preview để lấy `expectedVersion` và `baseFingerprint` mới), hoặc tất cả các ngày đều đã có lịch/nghỉ không thêm được ca nào khi bấm lưu.
  - `422 schedule.officer_ineligible` / `schedule.no_eligible_officers`: có cán bộ không hoạt động, sai phường hoặc phường chưa có cán bộ đủ điều kiện.
  - `503 schedule.iam_unavailable`: không lấy được danh sách cán bộ từ IAM; thử lại sau và không báo đã lưu.

### Sửa 16/12/2026 — Lưu cấu hình hệ thống bị 500 (SYS-SETTINGS-FIX-1216)

- **Lỗi:** `PUT /api/v1/system/settings/{key}` trả **500** với giá trị ngoài 1–366 (ví dụ `deadline.workingMinutes = 3240`, `deadline.dayStartMinute = 480`, `deadline.pauseOnRevision = 0`, `ai.reviewTemperaturePercent = -1`). Nguyên nhân: bảng `analytics.system_settings` còn ràng buộc DB `"Value" BETWEEN 1 AND 366` từ thời chỉ có khóa `analytics.lookbackDays`; SYS-SETTINGS-1212 mở rộng danh mục nhưng không đổi ràng buộc.
- **Sửa:** migration AnalyticsSystem `20261216022637_SystemSettingValueRange` đổi ràng buộc thành `"Value" BETWEEN -1 AND 1000000` (= khoảng chung của API); khoảng đúng của từng khóa vẫn do `SettingCatalog.Validate` kiểm và trả **400** `system.invalid_setting`. Script tay: `docs/sql/analytics-system-setting-value-range.sql` (idempotent).
- Request/response không đổi; FE không cần sửa.
- Dịch vụ đọc giá trị (AIOCR, Workflow, DocumentForm, IAM) nay ghi **một** cảnh báo log khi bắt đầu không đọc được AnalyticsSystem (lỗi mạng hoặc HTTP khác 2xx) và một dòng khi đọc lại được; vẫn giữ giá trị lần đọc trước.

## Giờ làm 8 giờ/ngày, 48 giờ/tuần và chỉ nhận hồ sơ trong ca — 16/12/2026 (WF-WS-09, WF-WS-13)

**Ai bị ảnh hưởng:** Manager xếp lịch; cán bộ tiếp nhận khi bấm "Nhận hồ sơ"; Manager khi giao/chuyển hồ sơ.

**1. Thời giờ làm việc bình thường.** Trước đây hệ thống bắt mỗi ngày có ca phải đủ **ít nhất** 8 giờ, nên không thêm được một ca sáng 4 giờ riêng lẻ. Nay đổi thành **không quá 8 giờ trong 1 ngày** và giữ **không quá 48 giờ trong 1 tuần** (Thứ Hai–Chủ Nhật, giờ Việt Nam). Áp dụng ở:
- `POST /api/v1/staffing/shifts`: vượt ngày → `400 staffing.daily_hours_exceeded`; vượt tuần → `400 staffing.weekly_hours_exceeded`.
- `PUT /api/v1/staffing/week-pattern`: `400 schedule.daily_hours_exceeded` / `schedule.weekly_hours_exceeded`.
- `POST /api/v1/staffing/schedules/bulk-assign`: 2 khung ca cộng lại quá 8 giờ → `400 schedule.daily_hours_exceeded`. Ngày làm tuần vượt 48 giờ vẫn tự bỏ qua như cũ.
- `PUT /schedules/{month}/draft`, `POST /schedules/{month}/publish`: `409 schedule.conflicts`, `details` chứa `DAILY_HOURS_EXCEEDED:{officerId}:{yyyy-MM-dd}`.

FE đổi mọi chỗ dùng mã cũ `daily_hours_insufficient` / `DAILY_HOURS_INSUFFICIENT` sang mã mới; mã cũ không còn trả về. Lịch đã lưu trước đây không bị sửa; ngày cũ dài hơn 8 giờ chỉ bị báo lỗi khi Manager sửa đúng ngày đó.

**2. Chỉ nhận hồ sơ mới khi đang trong ca.**
- `POST /api/v1/officer/applications/{id}/assign`: cán bộ không có ca làm đang diễn ra ở phường mình, hoặc đang nghỉ đã duyệt → `409 application.no_active_shift`, hồ sơ vẫn ở SUBMITTED cho người khác nhận. Cách xử lý: nhận lại trong ca; nếu lịch sai thì báo Manager sửa ca.
- `PUT /api/v1/manager/applications/{id}/assignee`: cán bộ đích không đang trong ca → `422 workflow.officer_unavailable`. Chọn cán bộ khác (danh sách `assignment-candidates` đã lọc theo ca).
- Hồ sơ **đã nhận** vẫn xử lý được vào ngày nghỉ, ngày lễ, ngoài giờ: nhận xét, yêu cầu bổ sung, xác nhận đủ giấy tờ, tiếp nhận tại quầy, trả lại đều không kiểm tra ca.
- Không đổi request/response thành công; không cần migration.

## Sửa lỗ hổng lịch làm, ca và nghỉ phép — 16/12/2026 (WF-WS-11, WF-WS-14 → WF-WS-17)

**Ai bị ảnh hưởng:** Manager xếp lịch, khai báo ngày đóng cửa và duyệt nghỉ; IT Admin khai báo ngày lễ toàn quốc; cán bộ xin nghỉ và xem lịch.

**1. Ngày đóng cửa/lễ khai báo sau khi đã xếp ca (WF-WS-15).**
- `POST /api/v1/staffing/closures`, `POST /api/v1/staffing/closures/national`: nay tự **hủy các ca chưa bắt đầu** trong ngày đó (phường đó hoặc mọi phường). Ca đang diễn ra lúc khai báo trong hôm nay được giữ. Response `ClosureChange` thêm `cancelledShifts` (số ca bị hủy).
- `POST /api/v1/staffing/closures/national/yearly`: response thêm `cancelledShifts`.
- `POST /api/v1/staffing/closures/{id}/cancel`: khôi phục các ca đã hủy vì ngày đó (trừ khi cán bộ đã có ca/nghỉ khác trùng giờ hoặc ngày đó vẫn còn ngày đóng cửa khác). Response thêm `restoredShifts`.
- Ca bị hủy có `cancellationReason` "Ngày đóng cửa/nghỉ lễ dd/MM/yyyy: …"; lịch cán bộ nhận thông báo `SHIFT_CHANGED` như hủy ca thường.

**2. Tạo ca lẻ vào ngày đóng cửa (WF-WS-15).** `POST /api/v1/staffing/shifts` rơi vào ngày đóng cửa/lễ trả `409 staffing.closure`. Nếu thật sự cần (trực lễ), gửi thêm `"allowClosure": true` trong body — giống `allowClosure` khi công bố lịch tháng. FE nên hỏi lại Manager rồi gửi lại với cờ này.

**3. Không xin nghỉ hồi tố (WF-WS-14).** `POST /api/v1/staffing/leaves` → `400 staffing.start_in_past`; nháp Word `POST/PATCH /api/v1/staffing/leave-drafts…` và `…/submit` → `400 leave.start_in_past` khi giờ bắt đầu nghỉ sớm hơn hiện tại quá 1 phút. Cách xử lý: chọn giờ bắt đầu từ bây giờ; với nháp đã tạo từ trước, sửa lại khoảng nghỉ rồi nộp.

**4. Xin nghỉ nhiều ngày qua ngày lễ (WF-WS-11 sửa).** Trước đây mọi ngày trong khoảng nghỉ phải có ca, nên đơn Thứ Năm → Thứ Hai đi qua ngày lễ/cuối tuần bị `no_scheduled_shift`. Nay chỉ cần khoảng nghỉ có **ít nhất một ca** của mình; ngày lễ, ngày đóng cửa, ngày không ca ở giữa được bỏ qua và không tính vào số ngày nghỉ. Từ 17/12/2026 (LEAVE-DAYS-1217) cách tính số ngày cũng theo đúng quy tắc này: ngày không có ca tính 0 trong kiểm hạn mức, số dư hạn mức và thống kê (ví dụ T5→T2 chỉ có ca T5, T2 = 2 ngày). Request/response không đổi. Vẫn trả `400 staffing.no_scheduled_shift` / `leave.no_scheduled_shift` khi cả khoảng không có ca nào; thông điệp không còn kèm ngày cụ thể.

**5. Duyệt nghỉ hủy ca trùng (WF-WS-16).** `POST /api/v1/staffing/leaves/{id}/decision` với `APPROVED`: các ca chưa kết thúc nằm **trọn** trong khoảng nghỉ bị hủy ("Nghỉ đã duyệt: …"); ca chỉ giao một phần được giữ. Thống kê `GET /leaves/statistics` và hạn mức vẫn tính đủ ngày nghỉ. Manager hủy đơn đã duyệt (`CANCELLED`) thì các ca chưa bắt đầu được khôi phục. Request/response không đổi; FE tải lại lịch sau khi duyệt.

**6. Cán bộ không cần xác nhận lịch (WF-WS-17).** `GET /api/v1/staffing/schedules/{month}` trả thêm `confirmationRequired: false`; mỗi `confirmations[]` có `confirmedAtUtc` luôn có giá trị và `autoConfirmed: true` nếu cán bộ chưa bấm xác nhận. FE ẩn nút "Xác nhận lịch" và nhắc xác nhận. `POST /schedules/{month}/confirm` vẫn chạy (không bắt buộc).

**Migration:** Workflow `20261216154433_ShiftAutoCancelLinks` thêm 2 cột null `cancelled_by_leave_id`, `cancelled_by_closure_id` vào `officer_shifts` (+ index). Không cấu hình mới.

## Hồ sơ kẹt ở cán bộ không còn xử lý được — 16/12/2026 (WF-ASSIGN-RESUBMIT-01, WF-ASSIGN-STRANDED-01)

Mã việc `ASSIGN-GAPS-1216`, chỉ dịch vụ ApplicationWorkflow, không migration, không cấu hình mới.

**Vấn đề đã sửa.** Hồ sơ đã có cán bộ phụ trách vẫn nằm yên khi cán bộ đó bị khóa tài khoản, chuyển phường, mất vai trò/lĩnh vực hoặc đang nghỉ: người khác không nhận được (hàng chờ chỉ hiện hồ sơ chưa gán), Manager không được báo, hạn tiền kiểm vẫn chạy.

### 1. Nộp lại khi cán bộ cũ đang nghỉ (tự động)

`POST /api/v1/applications/{id}/resubmit` của công dân **không đổi request/response**. Khác biệt: nếu cán bộ đang phụ trách đang trong thời gian nghỉ đã duyệt, hồ sơ về SUBMITTED **không cán bộ** (`assignedOfficerId = null` trong kết quả), lịch sử phân công có dòng `RELEASE` do "Hệ thống" với lý do "Hệ thống gỡ cán bộ khi công dân nộp lại: …". Manager và cán bộ một cửa của phường nhận thông báo như hồ sơ nộp lại vào hàng chờ chung (NOTIFY-RESUBMIT-01); cán bộ đang nghỉ nhận thông báo hồ sơ đã bị gỡ. Cán bộ bị khóa/chuyển phường không được phát hiện ở bước này — dùng mục 2.

### 2. Manager xem hồ sơ kẹt

`GET /api/v1/manager/applications/stranded` — Manager có phường (quyền đọc điều phối). Không tham số. Trả **mảng** (không phân trang), hạn tiền kiểm gần nhất trước:

```json
[{ "id": "…", "applicationCode": "HS-20261210-00000114", "procedureTitle": "…", "status": "UNDER_REVIEW",
   "officerId": "…", "officerName": "Nguyễn Văn B", "assignmentVersion": 3, "dueAtUtc": "2026-12-18T09:30:00Z",
   "reasons": ["ACCOUNT_INACTIVE"] }]
```

`reasons`: `NOT_IN_WARD` (cán bộ không còn trong danh sách cán bộ của phường — đã chuyển phường), `ACCOUNT_INACTIVE` (bị khóa), `WARD_MISMATCH`, `ROLE_MISMATCH` (không còn vai trò cán bộ một cửa), `CATEGORY_MISMATCH` (không còn được phân lĩnh vực của hồ sơ), `APPROVED_LEAVE` (đang nghỉ đã duyệt). Cán bộ chỉ đang ngoài ca **không** bị coi là kẹt. Lỗi: `403 dispatch.forbidden` (không phải Manager có phường), `503 dispatch.dependency_unavailable` (IAM lỗi — thử lại).

Gợi ý FE: thẻ/ô cảnh báo "N hồ sơ đang gắn cán bộ không còn xử lý được" trên màn điều phối; bảng có cột lý do (dịch mã ở trên), hạn tiền kiểm, ô chọn từng dòng.

### 3. Manager gỡ hàng loạt về hàng chờ

`POST /api/v1/manager/applications/stranded/release` — Manager có quyền ghi điều phối.

```json
{ "applicationIds": ["…", "…"], "reason": "Cán bộ B đã nghỉ việc" }
```

`applicationIds` 1–50, `reason` 5–500 ký tự; sai → `400 dispatch.invalid_input`. Server tự kiểm lại từng hồ sơ với dữ liệu IAM mới nhất. Kết quả `200`:

```json
{ "released": 2, "items": [
  { "applicationId": "…", "released": true, "skipped": null, "status": "SUBMITTED", "assignmentVersion": 4 },
  { "applicationId": "…", "released": false, "skipped": "USE_TRANSFER", "status": "DOCUMENTS_READY", "assignmentVersion": 3 } ] }
```

Hồ sơ được gỡ: UNDER_REVIEW → SUBMITTED, SUBMITTED và NEED_REVISION giữ trạng thái; hồ sơ vào hàng chờ chung, cán bộ đang trong ca nhận được. `skipped`: `NOT_FOUND`, `NOT_ASSIGNED` (đã không còn cán bộ), `USE_TRANSFER` (DOCUMENTS_READY — chuyển trực tiếp cho cán bộ khác bằng `POST /api/v1/manager/applications/{id}/assignments`), `INVALID_STATUS` (đã tiếp nhận/kết thúc), `OFFICER_AVAILABLE` (cán bộ đã xử lý được trở lại). Một hồ sơ bị bỏ qua không làm hỏng cả lô. Sau khi gọi: tải lại danh sách mục 2 và danh sách điều phối.

**Cách dùng sai thường gặp:** gửi ID từ danh sách cũ sau khi cán bộ đã được mở khóa → `OFFICER_AVAILABLE`, không có gì thay đổi; muốn giao thẳng cho người cụ thể thì dùng API chuyển cán bộ có sẵn thay vì gỡ.

## Sửa tên, ngừng hoạt động phường theo 2 bước và Manager đóng hồ sơ (WARD-LIFECYCLE-1223, 23/12/2026)

Trạng thái phường: `ACTIVE` → `stop-accepting` → `NOT_ACCEPTING` → `deactivate` → `INACTIVE`; `reactivate` đưa về `ACTIVE` từ hai trạng thái sau. Không có đường đi thẳng ACTIVE → INACTIVE, không xóa phường, không đổi mã phường, không tự chuyển hồ sơ sang phường khác.

### API quản trị phường (IAM)

Quyền: IT_ADMIN đang hoạt động có `iam.wards.manage`. `WardDto` = `{id,code,name,status,statusChangedAtUtc}`. Phường không tồn tại → `404 ward.not_found`.

| API | Dùng khi | Thành công | Lỗi thường gặp |
|---|---|---|---|
| `PUT /api/v1/accounts/wards/{wardId}` body `{"name":"Phường mới"}` | Sửa tên | 200 WardDto | `400 ward.invalid_name` (trống/quá 255), `400 ward.code_immutable` (gửi kèm `code`), `409 ward.name_taken` (trùng phường khác, không phân biệt hoa thường) |
| `POST …/{wardId}/stop-accepting` | Bước 1: ngừng nhận hồ sơ mới | 200 WardDto NOT_ACCEPTING; gọi lại vẫn 200 | `409 ward.invalid_status` nếu đang INACTIVE |
| `GET …/{wardId}/deactivation-check` | Xem trước số còn lại, không đổi gì | 200 `{status,activeStaffCount,openApplicationCount,documentsReadyCount,canDeactivate}` | `503 ward.workflow_unavailable` |
| `POST …/{wardId}/deactivate` | Bước 2: ngừng hẳn | 200 WardDto INACTIVE kèm `documentsReadyCount` | `409 ward.invalid_status` nếu còn ACTIVE; `409 ward.not_empty`; `503 ward.workflow_unavailable` |
| `POST …/{wardId}/reactivate` | Mở lại | 200 WardDto ACTIVE | — |

`409 ward.not_empty` có thêm ở cấp ngoài cùng của ProblemDetails: `activeStaffCount`, `openApplicationCount`, `documentsReadyCount`. Cách xử lý: xử lý hoặc đóng hết hồ sơ dở dang (SUBMITTED, UNDER_REVIEW, NEED_REVISION) trước, rồi chuyển phường, gỡ phường (`wardId = null`) hoặc khóa tài khoản cán bộ. DOCUMENTS_READY chỉ để cảnh báo, không chặn.

`503 ward.workflow_unavailable`: IAM chưa đếm được hồ sơ (Workflow lỗi hoặc thiếu cấu hình `Workflow:BaseUrl`/`Analytics:ServiceKey`). Phường không bị đổi; thử lại sau.

### Ảnh hưởng khi tạo và nộp hồ sơ (Workflow)

`POST /api/v1/applications` và `POST /api/v1/applications/{id}/submit`: phường NOT_ACCEPTING → `409 ward.not_accepting`; INACTIVE → `409 ward.inactive`; không xác minh được với IAM → `503 application.iam_unavailable`, bản nháp giữ nguyên. Nộp lại hồ sơ NEED_REVISION, cán bộ xử lý và công dân hủy nháp không bị chặn.

### Manager đóng hồ sơ tiền kiểm

`POST /api/v1/manager/applications/{id}/cancel`, Bearer MANAGER có `workflow.manager.cancel`:

```json
{ "reason": "Công dân không bổ sung giấy tờ sau nhiều lần nhắc", "expectedAssignmentVersion": 3 }
```

`reason` bắt buộc 5–500 ký tự và **được gửi cho công dân**, vì vậy không ghi nội dung nội bộ. `expectedAssignmentVersion` tùy chọn. Thành công trả 200 `{application, assignedOfficerId, resubmitCount, currentVersionNumber}` như các API phân công, hồ sơ CANCELLED, cán bộ được gỡ. Đây là đóng tiền kiểm, không phải từ chối hành chính.

| Lỗi | Nguyên nhân / xử lý |
|---|---|
| `400 invalid_input` | Lý do thiếu hoặc sai độ dài |
| `403 forbidden` | Hồ sơ phường khác hoặc hồ sơ của chính Manager. Thiếu quyền/vai trò cũng 403 nhưng do bước phân quyền trả |
| `404 application.not_found` | Không có hồ sơ |
| `409 application.invalid_status` | Hồ sơ không ở SUBMITTED, UNDER_REVIEW, NEED_REVISION (kể cả đã đóng) |
| `409 application.version_conflict` | Phân công vừa đổi; tải lại hồ sơ |

`ApplicationDto` có thêm `cancelledBy` (`CITIZEN`/`MANAGER`/null) và `cancelReason`. FE hiện "Phường đã đóng hồ sơ: {cancelReason}" khi `cancelledBy = MANAGER`. Danh sách hồ sơ rút gọn không có hai trường này.

### API nội bộ

`GET /internal/wards/{wardCode}/application-counts`, header `X-Analytics-Key`; trả `{openApplicationCount, documentsReadyCount}`; sai khóa 401. Chỉ IAM gọi, không mở qua Gateway cho FE.
