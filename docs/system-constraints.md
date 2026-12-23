# WardMate — Sổ tay ràng buộc hệ thống

## WF-WS — 05/11/2026, Asia/Saigon

| ID | Phạm vi, quy tắc, lỗi và cách khắc phục |
|---|---|
| WF-WS-01 | Workflow sở hữu nháp, revision, leave và audit. Nháp chỉ của cán bộ trong phường đang đăng nhập; Manager cùng phường chỉ đọc bản đã nộp. Nộp yêu cầu revision đã lưu theo metadata hiện tại, cùng khóa phường với quyết định/dispatch. 409 thì tải lại. Unique key theo actor chống tạo/nộp trùng; không gửi UUID cho người khác dùng. |
| WF-WS-02 | Cập nhật 05/11/2026: WorkSchedule:SharedLeaveTemplate:TemplateVersionId và TemplateSha256 áp dụng cho mọi wardCode hợp lệ, kể cả phường vừa tạo. Nếu chưa khai báo cả hai key chung thì giữ cấu hình cũ WorkSchedule:Wards:{ward}. Nếu chỉ khai báo một key chung hoặc cặp chung sai, không ghép với giá trị cũ; GET current trả 503. RequireWord chung ưu tiên khi khai báo, nếu bỏ trống dùng policy cũ của phường (mặc định false). Quyền truy cập nháp và đơn vẫn kiểm tra chủ sở hữu/phường. Đổi mẫu bằng version mới. Provision mẫu bất biến tại templates/{versionId dạng N}.docx trong container private workflow-leave-documents, cấu hình AzureBlob:ConnectionString bằng secret. Thiếu/sai mẫu, file hoặc Blob ->503; không đánh dấu đã lưu. DOCX ≤10 MiB, tối đa 2.000 entry và 64 MiB giải nén theo metadata ZIP; kiểm tra main part/body, từ chối quan hệ External và macro đã nhận diện. Không suy thời gian nghỉ từ nội dung Word. CleanupOrphans mặc định tắt; khi bật, chỉ xóa object revision không có bản ghi sau 7 ngày, có điều kiện ETag; không xóa template hoặc revision được tham chiếu. |
| WF-WS-03 | Tháng theo UTC+7, thuộc tháng bắt đầu ca. Preview không giữ chỗ; khi publish kiểm tra lại dưới khóa phường và khóa đọc lịch đóng cửa. Ca nháp không tham gia availability. Fingerprint được tính từ ca chính thức nên sửa qua API cũ cũng làm nháp lỗi thời. 409 phải lấy lại ca/nháp; không tự ghi đè. Manager chỉ công bố ca tương lai hoặc giữ nguyên ca đã bắt đầu. Xác nhận là dấu nhận lịch cá nhân, không tính chấm công. Các ngày bị thêm/sửa ca trong nháp phải đạt quy tắc thời lượng (`WF-WS-09`). |
| WF-WS-04 | Cập nhật 07/12/2026: `/api/v1/staffing/shift-change-requests` là luồng **xin nghỉ theo ca làm trong ngày** (chỉ cần `shiftId`, `expectedVersion`, `reason`, không bắt buộc Word dù phường bật `wordRequired`). Một yêu cầu `PENDING`/ca và không trùng đơn `OfficerLeave` đang `PENDING`/`APPROVED`. Cán bộ chủ đơn được tự hủy (`CANCELLED`) khi còn `PENDING`; Manager duyệt `APPROVED` hoặc từ chối `REJECTED` dưới khóa phường. Khi duyệt `APPROVED`: hệ thống cập nhật đồng bộ cả hai bên trong cùng giao dịch — hủy ca làm (`CancelledAtUtc`, `Version++`) và tạo `OfficerLeave` trạng thái `APPROVED` (+ `OfficerLeaveDecision`, liên kết `leave_id`) cho đúng khung giờ ca; các ngày đã duyệt nghỉ ca không bị chặn ngược bởi quy tắc 8h/ngày khi sửa lịch ngày khác. Không tự bàn giao hồ sơ. |
| WF-WS-05 | Event STAFFING v3 vào workflow_outbox cùng giao dịch. Analytics dedup theo EventId, lọc người nhận qua IAM theo phường, chỉ phát IN_APP, không gửi lý do nghỉ/DOCX. Rollout IAM → Analytics → Workflow để consumer hiểu v3 trước khi producer phát. |
| WF-WS-06 | `GET /api/v1/staffing/ward-shifts?year=&month=` chỉ dành cho MANAGER có `workflow.staffing.manage`. Tháng theo UTC (year 2000–2100, month 1–12). Trả về ca nằm một phần trong tháng (startsAtUtc < đầu tháng+1 && endsAtUtc > đầu tháng). Kết quả nhóm theo officerId; ca đã hủy vẫn trả về — FE tự lọc theo cancelledAtUtc. Không có phân trang, chỉ dùng cho tháng hiện tại hoặc lân cận (tránh query quá lớn). |
| WF-WS-07 | Chế độ thử nghiệm: `Staffing:SkipShiftCheck=true` (biến môi trường `Staffing__SkipShiftCheck=true` trên Azure) bỏ qua kiểm tra ca làm hiện tại (`NO_ACTIVE_SHIFT`) ở các điểm: danh sách ứng viên phân công (`assignment-candidates`), cán bộ tự nhận hồ sơ (`POST /officer/applications/{id}/assign`) và Manager giao/chuyển (`PUT /manager/applications/{id}/assignee`) theo WF-WS-13, giao việc tham vấn (`consultations/{id}/dispatch`), chuyển hồ sơ cho chuyên gia (`consultations/{id}/close` với `TRANSFER_TO_SPECIALIST`). Điều kiện nghỉ phép đã duyệt (`APPROVED_LEAVE`) vẫn áp dụng bình thường. Khi bật, endpoint `assignment-candidates` và `specialist-candidates` trả thêm header `X-Staffing-Shift-Check: skipped`. Mặc định `false`; tuyệt đối không bật trên production. Nguồn: `StaffingLocks`, `DispatchService`, `ConsultationService`, `StaffingOptions`. |
| WF-WS-08 | Quản lý mẫu đơn xin nghỉ phép theo phường (Ward Leave Template): Manager phường (`MANAGER`, `workflow.staffing.manage`) có quyền upload mẫu đơn Word mới cho phường của mình (`POST /api/v1/staffing/leave-templates`, multipart form `file`, tối đa 10 MiB). Chấp nhận cả `.docx` (OpenXML zip hợp lệ, không macro/vba/link ngoài) và `.doc` (OLE2 binary hợp lệ, có stream `WordDocument`, không có stream `_VBA_PROJECT`). MIME type `.doc` → `application/msword`, `.docx` → `application/vnd.openxmlformats-officedocument.wordprocessingml.document`. Mẫu mới lưu Blob `templates/{id:N}.docx`, ghi bảng `ward_leave_templates` (`is_active=true`) và vô hiệu hóa mẫu active cũ của phường. Khi cán bộ/Manager gọi `GET /api/v1/staffing/leave-templates/current`, hệ thống ưu tiên lấy mẫu active từ DB của phường; nếu chưa có trong DB, tự động fallback đọc từ cấu hình `LeaveTemplateSettings` (shared/legacy config) để đảm bảo tương thích ngược. Mọi người có quyền `workflow.staffing.read` (cả Manager lẫn cán bộ) đều có thể lấy current template và tải file qua `GET /api/v1/staffing/leave-templates/{id}/docx`. Manager xem danh sách các mẫu đã upload của phường qua `GET /api/v1/staffing/leave-templates`. Cán bộ thông thường không có quyền upload mẫu (403 `leave.forbidden`). Nguồn: `WardLeaveTemplate`, `LeaveDraftService`, `LeaveDraftsController`, `WorkflowDbContext`. |
| WF-WS-09 | Quy tắc thời lượng & số ca làm (`ShiftDurationRules`): tính theo giờ Việt Nam (`UTC+07:00`). Khi thêm ca qua `POST /api/v1/staffing/shifts`, lưu mẫu tuần `PUT /week-pattern`, hoặc thêm/sửa ca trong `PUT /schedules/{month}/draft` / `POST /schedules/{month}/publish`: **(0) mỗi ngày một cán bộ chỉ được xếp tối đa 2 ca làm** (`400 staffing.daily_shift_limit_exceeded`, `400 schedule.daily_shift_limit_exceeded`, hoặc `DAILY_SHIFT_LIMIT_EXCEEDED:...`); (1) **sửa 16/12/2026:** ngày có ca bị thêm/sửa có tổng thời lượng các ca hoạt động **không quá `8 giờ`** (thời giờ làm việc bình thường; ca vắt qua nửa đêm được chia theo từng ngày lịch; trước đây là `>= 8 giờ`, nay bỏ; bỏ qua ngày không thay đổi so với lịch chính thức để giữ nguyên lịch sử và ngày có ca nghỉ được duyệt); (2) tổng thời lượng ca hoạt động trong tuần Thứ Hai–Chủ Nhật (tính theo phần giao thực tế với từng tuần, gồm cả ca tuần giao thoa tháng khác) không vượt quá `48 giờ`. Vi phạm giờ ở `CreateShift` trả `400 staffing.daily_hours_exceeded` / `staffing.weekly_hours_exceeded`; mẫu tuần trả `400 schedule.daily_hours_exceeded` / `schedule.weekly_hours_exceeded`; xếp hàng loạt trả `400 schedule.daily_hours_exceeded`; ở lịch tháng trả `409 schedule.conflicts` kèm `DAILY_HOURS_EXCEEDED:...` / `WEEKLY_HOURS_EXCEEDED:...`. Nguồn: `ShiftDurationRules`, `StaffingService.CreateShift`, `MonthlyScheduleService`. |
| WF-WS-10 | Thống kê lịch nghỉ (`GET /api/v1/staffing/leaves/statistics`): chỉ hỗ trợ `year` 2000–2100 và tùy chọn `month` 1–12 theo `UTC+07:00`. Cán bộ (`workflow.staffing.read`, không phải Manager) chỉ xem được dữ liệu của chính mình (`403 staffing.forbidden` nếu truyền `officerId` khác); Manager xem toàn bộ cán bộ thuộc phường (lấy danh sách cán bộ hoạt động từ IAM kết hợp người từng phát sinh nghỉ trong kỳ) hoặc lọc 1 `officerId` thuộc phường (`404 staffing.not_found` nếu ngoài phạm vi). Thời gian nghỉ `APPROVED` giao qua ranh giới tháng/năm được cắt đúng phần nằm trong kỳ; **tính số ngày nghỉ (`approvedDays`, kiểu `double`) theo số ca trong ngày**: ngày có 2 ca mà nghỉ 1 ca tính `0.5` ngày, nghỉ hết hoặc ngày chỉ có 1 ca tính `1.0` ngày (tính cả ca đã hủy do `ShiftChangeRequest APPROVED`); cộng đủ `approvedHours`. Khi xem cả năm (`month == null`) trả thêm `monthlyBreakdown` 12 tháng. Nguồn: `LeaveStatisticsCalculator`, `StaffingService.LeaveStatistics`, `StaffingController`. |
| WF-WS-11 | Xin nghỉ phải có ca làm (`09/12/2026`, **sửa 16/12/2026**): trên mọi luồng xin nghỉ của cán bộ — `POST /api/v1/staffing/leaves` (`400 staffing.no_scheduled_shift`), nháp Word `POST /api/v1/staffing/leave-drafts`, `PATCH /api/v1/staffing/leave-drafts/{id}`, `POST /api/v1/staffing/leave-drafts/{id}/submit` (`400 leave.no_scheduled_shift`) — khoảng xin nghỉ phải giao với **ít nhất một** ca làm còn hiệu lực của chính cán bộ (`CancelledAtUtc == null`, đúng `WardCode`). Trước 16/12 mỗi ngày trong khoảng đều phải có ca, nên đơn nhiều ngày đi qua ngày lễ/cuối tuần bị chặn; nay ngày lễ, ngày đóng cửa và ngày không có ca nằm trong khoảng nghỉ được bỏ qua và **không tính vào số ngày nghỉ** (số ngày nghỉ vẫn tính theo ca giao với đơn). **Sửa 17/12/2026 (LEAVE-DAYS-1217):** trước đó `LeaveStatisticsCalculator.CalculateDayLeaveWeight` vẫn tính 1 ngày cho ngày không có ca, nên đơn T5→T2 qua lễ/cuối tuần bị tính 5 ngày thay vì 2; nay ngày không có ca trả 0. Áp dụng cho kiểm hạn mức khi gửi/duyệt (`LeaveQuotaService.ValidateAgainstQuotaAsync`), số ngày đã duyệt/đang chờ/còn lại (`/api/v1/staffing/leave-quotas/...`) và `approvedDays` của `GET /api/v1/staffing/leaves/statistics`. Ca bị hủy bởi đơn nghỉ đã duyệt (`CancelledByLeaveId` hoặc yêu cầu đổi ca đã duyệt) vẫn được tính là có ca. Đơn cũ có ngày không ca sẽ giảm số ngày khi tính lại (tính tại thời điểm đọc, không lưu số ngày). Luồng xin nghỉ theo ca (`POST /api/v1/staffing/shift-change-requests`) giữ nguyên (bắt buộc `shiftId` tồn tại, chưa hủy, chưa bắt đầu). Không phụ thuộc `Staffing:SkipShiftCheck`. Nguồn: `LeaveRequestRules.HasAnyShift`, `StaffingLocks.LeaveWindowProblemAsync`, `StaffingService.RequestLeave`, `LeaveDraftService`. Test: `Workflow/OfficerLeaveScheduleValidationTests`, `Workflow/LeaveStatisticsTests`, `Workflow/LeaveQuotaAndHolidayNoticeTests`. |
| WF-WS-13 | Chỉ nhận hồ sơ mới khi đang trong ca (`16/12/2026`, `WF-CLAIM-SHIFT-01` trong code): (1) cán bộ tự nhận hồ sơ `POST /api/v1/officer/applications/{id}/assign` phải đang có ca làm còn hiệu lực của đúng phường bao trùm thời điểm hiện tại và không trong khoảng nghỉ `APPROVED`, nếu không trả `409 application.no_active_shift` và hồ sơ giữ nguyên; (2) Manager giao/chuyển hồ sơ cho cán bộ khác `PUT /api/v1/manager/applications/{id}/assignee` yêu cầu cán bộ đích đang trong ca như vậy, nếu không trả `422 workflow.officer_unavailable` (giống `POST /api/v1/manager/applications/{id}/assignments`). Ngày nghỉ, ngày lễ hoặc ngoài giờ không có ca thì không nhận được hồ sơ mới, nhưng **mọi thao tác trên hồ sơ đã nhận trước đó** (nhận xét, yêu cầu bổ sung, xác nhận đủ giấy tờ, tiếp nhận tại quầy, trả lại) **không kiểm tra ca**. Nếu Manager xếp ca vào ngày lễ thì cán bộ có ca đó vẫn nhận được. `Staffing:SkipShiftCheck=true` (WF-WS-07) bỏ qua phần ca nhưng vẫn chặn nghỉ đã duyệt. Giới hạn: kiểm tra ca chạy trước khóa ghi hồ sơ, nên ca bị hủy đúng lúc bấm nhận có thể lọt một lần. Nguồn: `IOfficerShiftGuard`, `OfficerShiftGuard`, `StaffingLocks.Availability`, `ReviewHandlers` (CLAIM), `AssignmentHandlers` (ManageAssignee). Test: `Workflow/ClaimShiftGuardTests`. |
| WF-WS-14 | Không xin nghỉ hồi tố (`16/12/2026`): mọi đường xin nghỉ của cán bộ ở WF-WS-11 yêu cầu thời điểm bắt đầu nghỉ `>= bây giờ - 1 phút` (sai số độ trễ mạng). Vi phạm trả `400 staffing.start_in_past` (đơn thường) hoặc `400 leave.start_in_past` (nháp Word, kiểm cả lúc nộp: nháp tạo trước nhưng nộp khi giờ bắt đầu đã qua cũng bị chặn — sửa lại giờ bắt đầu rồi nộp). Xin nghỉ theo ca đã chặn ca đã bắt đầu từ trước, giữ nguyên. Nguồn: `LeaveRequestRules.StartsInPast`, `StaffingLocks.LeaveWindowProblemAsync`. |
| WF-WS-15 | Ngày đóng cửa/lễ và ca làm (`16/12/2026`): (1) khai báo ngày đóng cửa (`POST /api/v1/staffing/closures` của phường, `POST /api/v1/staffing/closures/national` toàn quốc, và đồng bộ ngày lễ cả năm `POST /api/v1/staffing/closures/national/yearly`) **hủy các ca chưa bắt đầu** có giờ bắt đầu trong ngày đó (UTC+07) của phường đó hoặc mọi phường nếu toàn quốc; ca đã bắt đầu trước lúc khai báo trong hôm nay được giữ. Ca hủy ghi lý do "Ngày đóng cửa/nghỉ lễ dd/MM/yyyy: …", `Version++`, sự kiện `SHIFT_CHANGED`, cột `cancelled_by_closure_id`; response có `cancelledShifts`. (2) Hủy ngày đóng cửa (`POST /api/v1/staffing/closures/{id}/cancel`) khôi phục các ca đó (nếu cán bộ không có ca khác/nghỉ đã duyệt trùng giờ và không còn ngày đóng cửa khác cùng ngày); response có `restoredShifts`. (3) `POST /api/v1/staffing/shifts` rơi vào ngày đóng cửa trả `409 staffing.closure`, trừ khi gửi `allowClosure: true` (giống công bố lịch tháng). Ca Manager cố ý xếp vào ngày lễ theo ngoại lệ vẫn được nhận hồ sơ (WF-WS-13). Nguồn: `ShiftAutoCancel`, `CalendarClosureService`, `StaffingService.CreateShift`, `StaffingLocks.ClosureHitAsync`. Migration Workflow `20261216154433_ShiftAutoCancelLinks`. |
| WF-WS-16 | Duyệt nghỉ và ca làm (`16/12/2026`): Manager duyệt đơn nghỉ (`POST /api/v1/staffing/leaves/{id}/decision` `APPROVED`) thì trong cùng giao dịch **hủy các ca chưa kết thúc nằm trọn trong khoảng nghỉ** (lý do "Nghỉ đã duyệt: …", `Version++`, `SHIFT_CHANGED`, cột `cancelled_by_leave_id`). Ca chỉ giao một phần với khoảng nghỉ được giữ (cán bộ làm phần còn lại; việc nhận hồ sơ trong phần nghỉ vẫn bị chặn bởi `APPROVED_LEAVE`). Thống kê nghỉ và hạn mức tiếp tục tính các ca đã hủy theo đơn đã duyệt, nên số ngày nghỉ không về 0. Manager hủy đơn đã duyệt (`CANCELLED`) thì khôi phục các ca chưa bắt đầu đã hủy theo đơn đó (nếu không trùng ca/nghỉ khác); không hoàn lại phần nghỉ đã qua. Nguồn: `ShiftAutoCancel`, `StaffingService.DecideLeave`, `StaffingService.LeaveStatistics`, `LeaveQuotaService.LoadYearDataAsync`. |
| WF-WS-17 | Không cần cán bộ xác nhận lịch (`16/12/2026`): lịch Manager công bố có hiệu lực ngay. `GET /api/v1/staffing/schedules/{month}` trả `confirmationRequired = false`; mỗi mục `confirmations[]` có `confirmedAtUtc` (biên nhận cũ nếu có, nếu không thì thời điểm công bố gần nhất của tháng hoặc lúc tạo ca) và `autoConfirmed = true`. Endpoint xác nhận cũ vẫn chạy để tương thích nhưng FE nên ẩn nút. Nguồn: `MonthlyScheduleService.Month`. |

Nguồn: LeaveDraftService, LeaveBlobMaintenance, MonthlyScheduleService, StaffingService, WorkflowOutbox, WorkflowNotificationConsumer, NotificationInboxWorker, IAM NotificationRecipients. Lịch sử 05/11: thêm WF-WS-01..05. Các kiểm tra publisher/consumer local dùng RabbitMQ thật và danh bạ fixture; chưa có nghiệm thu FE hoặc Azure.

## Bổ sung TASK-31–33 — 21/10/2026 (Asia/Saigon)

Các luật sau đã triển khai trong source local. Chưa xác nhận Azure. Luật cũ vẫn giữ nguyên;
phần này chỉ áp dụng Analytics/Feedback và nguồn tổng hợp nội bộ Workflow.

| ID | Điều kiện/phạm vi đã kiểm tra | Lỗi, khắc phục và nguồn |
|---|---|---|
| ANA-01 | Bearer JWT hợp lệ; mỗi API dashboard/job/feedback đọc lại IAM access-context, so UserId với sub. Role MANAGER và ward không rỗng mới đọc dashboard; role REGISTERED_CITIZEN mới gửi/xem feedback; IT_ADMIN mới chạy/xem job toàn hệ thống. Không dùng role/ward cũ trong JWT làm quyết định cuối. | 401 tài khoản/token sai, 403 role/ward thiếu, 503 IAM lỗi; đăng nhập lại/cấu hình IAM, không fail-open. `AnalyticsSystem.API/AnalyticsAccess.cs`, `NotificationSecurity.cs`. |
| ANA-02 | Dashboard lọc ward từ IAM trước tổng hợp/phân trang. Không nhận ward scope từ client, nhóm thiếu ward không được Manager xem. Nhận xét không public, không trả CitizenId. | Người khác phường thấy dữ liệu phường của họ hoặc danh sách rỗng; không có chế độ xem toàn quốc ngầm. `AnalyticsService.cs`. |
| ANA-03 | From/To gồm hai đầu, ngày UTC+7, From >= 2000-01-01, không tương lai, tối đa 366 ngày. Page 1–100000, PageSize 1–100; ProcedureId không GUID rỗng. | 400 ValidationProblemDetails hoặc `validation.date_range`/`validation.failed`; sửa query. `AnalyticsContracts.cs`, `AnalyticsController.cs`. |
| ANA-04 | Đếm theo sự kiện lịch sử: nộp đầu DRAFT→SUBMITTED, nộp lại NEED_REVISION→SUBMITTED, xác nhận DOCUMENTS_READY. Approved/Rejected cũ tách riêng. Cán bộ là ChangedBy, không dùng assignedOfficer hiện tại. Thời gian từ lần nộp đầu đến xác nhận, gồm thời gian chờ/bổ sung. | Không dùng tổng các cột làm tổng hồ sơ duy nhất, không dùng elapsed làm giờ lao động. Nguồn thiếu lịch sử thì không có số liệu suy đoán. `WorkflowAnalyticsSource.cs`. |
| ANA-05 | Workflow chưa có deadline chuẩn hóa: tỷ lệ đúng/trễ hạn null, `UNAVAILABLE_NO_WORKFLOW_DEADLINE`. | Giới hạn còn lại của TASK-32: phải có hợp đồng deadline/lịch làm việc/tạm dừng xử lý từ Workflow trước khi tính SLA thực. Không suy từ chuỗi mô tả thủ tục. `AnalyticsService.cs`, `AnalyticsContracts.cs`. |
| ANA-06 | Nguồn nội bộ dùng key chuyên biệt >=32 byte, so hash constant-time, contract version=1; chỉ trả aggregate và ID cán bộ/thủ tục/ward. Tối đa 100000 history rows/ngày, transaction RepeatableRead. | 401 key sai/thiếu; 400 ngày sai; 503 quá giới hạn, cần chia nguồn. Không đọc chéo DB. `AnalyticsSourceController.cs`, `WorkflowAnalyticsSource.cs`, `AnalyticsWorkflowClient.cs`. |
| ANA-07 | Hai bảng metric + watermark ngày được thay thế atomically, advisory lock PostgreSQL theo ngày lấy trước đọc nguồn; snapshot sai/nguồn lỗi rollback, giữ số liệu cũ. Job retry 3 lần. | Có thể hoàn thành một số ngày trước khi ngày khác lỗi; xem coverage + job status, rebuild lại khoảng an toàn. `AnalyticsAggregationJob.cs`. |
| ANA-08 | JobsEnabled mặc định false. Khi bật phải có service key giống Workflow, LookbackDays 1–366, PostgreSQL storage schema analytics_jobs. Cron mặc định 01:15 UTC+7, nhìn lại 7 ngày; server phải luôn chạy. | 503 jobs_disabled; startup lỗi nếu cấu hình sai. Nhập/sửa lịch sử ngoài lookback cần IT_ADMIN rebuild. Không mở dashboard Hangfire. `AnalyticsRegistration.cs`, API/Program.cs, AnalyticsController.cs. |
| ANA-09 | MissingDates không đồng nghĩa không có hồ sơ; ngày có watermark nhưng nguồn cũ vẫn có thể stale. API trả timestamp nguồn/cập nhật và coverage, đọc metric + watermark trong cùng DB snapshot. | FE đánh dấu chưa đầy đủ/đã cũ thay vì công bố 0 hồ sơ; đợi/chạy lại job. `AnalyticsService.cs`. |
| FB-01 | CitizenId chỉ từ IAM/sub; POST kiểm tra Workflow bằng token của người gọi và so chủ hồ sơ, ID, procedure/ward. DOCUMENTS_READY hoặc OFFICIALLY_RECEIVED được đánh giá. Không coi APPROVED cũ là sẵn sàng tự động. | 404 không thuộc chủ/không có; 409 not_ready; 503 nguồn lỗi/thiếu thông tin. `AnalyticsService.cs`, `CitizenFeedbackController.cs`. |
| FB-02 | Rating nguyên 1–5, comment <=2000 ký tự, trim, trắng thành null, body <=16KiB; mỗi ApplicationId một đánh giá (unique DB), DB check rating. Không có sửa/xóa. | 400 sai nội dung, 413 body lớn, 409 already_exists kể cả request đồng thời. GET lại bản ghi sau duplicate. FE escape comment khi render. `AnalyticsContracts.cs`, `AnalyticsDbContext.cs`, controller/service. |
| FB-03 | GET chỉ đọc feedback có CitizenId hiện tại; không gọi Workflow lại. Manager xem theo ward snapshot tại lúc đánh giá. Điểm trung bình có trọng số; satisfaction = tỷ lệ sao 4–5; chưa có đánh giá trả average/rate null. | 404 feedback của người khác/chưa có. Luật hiện tại không di chuyển feedback khi hồ sơ chuyển ward sau này; nếu thêm chuyển ward cần hợp đồng đồng bộ. `AnalyticsService.cs`. |
| FB-04 | Kiểm tra trạng thái qua HTTP và ghi feedback ở DB riêng không phải distributed transaction. | Có cửa sổ giữa đọc Workflow và lưu feedback; vòng đời hiện tại DOCUMENTS_READY kết thúc, nếu bổ sung reopen phải thêm version/eligibility contract. Không tuyên bố bảo đảm trạng thái xuyên hai DB tại cùng một thời điểm. |

Nguồn Analytics viết tắt trong bảng nằm dưới
`src/Services/WardMate.Services.AnalyticsSystem`; nguồn Workflow dưới
`src/Services/WardMate.Services.ApplicationWorkflow`. Schema `analytics` gồm
`daily_performance_metrics`, `application_procedure_metrics`, `citizen_feedback`, `metric_refreshes`.
Khóa metric gồm date/ward/procedure và thêm officer cho hiệu suất. Không tạo FK sang database khác.
Migration history riêng `analytics.__AnalyticsMigrationsHistory`, connection AnalyticsDatabase hoặc
fallback NotificationsDatabase của cùng AnalyticsSystem. Giữ secrets trong env/secret store, không commit.

Nhật ký 21/10/2026: thêm ANA-01..09 và FB-01..04; TASK-31 worker/metrics, TASK-32 dashboard có giới hạn
SLA rõ ràng, TASK-33 feedback. Các rule không biến DOCUMENTS_READY thành phê duyệt hành chính.

Cập nhật: 15/10/2026, Asia/Saigon (UTC+07:00).

Tài liệu này tổng hợp các ràng buộc nghiệp vụ, dữ liệu, quyền truy cập và cấu hình
đã đối chiếu với mã nguồn hiện tại. Dùng để thiết kế FE, kiểm tra API và bảo trì BE.
Đây không phải xác nhận rằng bản đang chạy trên Azure đã chứa mọi thay đổi này.

Hướng dẫn gọi từng API nằm trong [api-guide.md](api-guide.md).
Các giới hạn chưa được bảo đảm được ghi riêng ở cuối tài liệu.

## Cách đọc và cập nhật

- Mỗi nhóm có mã ổn định, ví dụ `IAM-01`, `WF-04`. Khi sửa quy tắc, sửa ngay
  nhóm tương ứng; không tạo thêm tài liệu ràng buộc riêng cho mỗi task.
- “Bắt buộc” nghĩa là phải có giá trị hợp lệ, không chỉ có tên thuộc tính trong JSON.
- `null`, chuỗi rỗng và mảng rỗng không luôn tương đương. Gửi đúng kiểu DTO.
- Giới hạn ký tự khác giới hạn byte: mật khẩu và dữ liệu form có kiểm tra UTF-8.
- Ràng buộc ở một API không mặc nhiên áp dụng cho tất cả API khác.
- Khi thêm/sửa/xóa ràng buộc: cập nhật điều kiện, phạm vi, phản hồi lỗi, nguồn mã,
  ví dụ hoặc cách khắc phục và nhật ký cuối file trong cùng phiên làm việc.
- Không ghi mật khẩu, JWT, API key, connection string hoặc dữ liệu người thật vào đây.

## 1. Quy tắc chung và bảo mật trình duyệt

### SYS-01 — Danh tính, quyền và phạm vi dữ liệu

- API có bảo vệ yêu cầu Bearer access token hợp lệ. Có role không có nghĩa là được
  thao tác trên mọi bản ghi: còn kiểm tra permission, chủ sở hữu, phường và trạng thái.
- Một permission có thể dùng cho nhiều API. Không có quy tắc “mỗi API một permission”.
- ID do FE truyền không thay thế danh tính trong token. Người dùng không được tự
  khai `UserId`/`OfficerId` của người khác để vượt qua kiểm tra chủ sở hữu.
- Workflow lấy access context hiện tại từ IAM cho request đã xác thực, thay các
  role/permission/phường cũ trong JWT bằng dữ liệu hiện hành. IAM không truy cập
  được thì trả lỗi phụ thuộc, không tự cho phép thao tác.
- DocumentForm còn dùng các policy theo role và kiểm tra quyền truy cập hồ sơ qua
  Workflow. Không mô tả toàn hệ thống là đã chỉ dùng permission ở mọi endpoint.
- Một số truy vấn trả 404 cho dữ liệu ngoài phạm vi để không tiết lộ bản ghi tồn tại.

### SYS-02 — JWT và cookie

- JWT được kiểm tra chữ ký HS256, issuer, audience và thời hạn; các service phải
  có cấu hình tương thích. IAM dùng `ClockSkew = 0`.
- Giá trị mặc định trong `JwtOptions`: access token 15 phút, refresh token 7 ngày.
  Cấu hình môi trường có thể ghi đè; không coi đây là thời gian cố định trên Azure.
- Refresh token nằm trong cookie `refreshToken`, `HttpOnly`, path `/api/v1/auth`.
  Response đăng nhập cho trình duyệt không chứa bí mật refresh token.
- Cookie mặc định `Secure`; chỉ cho phép HTTP localhost khi môi trường Development
  và bật rõ `AllowInsecureLocalhost`. `SameSite` là cấu hình, mặc định trong lớp là Strict.
- FE cần gửi cookie khi refresh/logout. Không trộn `localhost` và `127.0.0.1`.
  Cookie bị trình duyệt chặn có thể khiến đăng nhập thành công nhưng refresh thất bại.

### SYS-03 — CSRF, CORS và reverse proxy

- Các action gắn `BrowserAuthProtection` yêu cầu `X-CSRF-Protection: 1`.
- Nếu có `Origin`, origin phải trùng scheme/host hiện tại hoặc nằm trong CORS được phép.
  Thiếu/sai header hoặc origin bị từ chối: 403 `iam.csrf_rejected`.
- Origin CORS phải chính xác, không wildcard, không path và không dấu `/` cuối URL.
  Ngoài Development, origin phải HTTPS; cấu hình sai có thể làm ứng dụng không khởi động.
- Cho phép credentials không có nghĩa là cho phép mọi origin. Các method cho phép:
  GET, POST, PUT, PATCH, DELETE, OPTIONS. Header cho phép gồm Content-Type,
  Authorization, X-CSRF-Protection và X-SignalR-User-Agent.
- IAM xử lý forwarded headers trước các middleware phụ thuộc scheme/host.
  Khi triển khai phải bảo đảm ingress chuyển header đúng; cấu hình tin proxy không
  phải lý do để công khai container cho mọi nguồn tự gửi header giả.

### SYS-04 — Giao dịch và lỗi

- Mỗi service quản lý database riêng. ID liên service là liên kết logic, không phải
  khóa ngoại PostgreSQL nối xuyên database.
- Transaction trong một database không tạo transaction nguyên tử giữa nhiều service.
- FE nên đọc `code`, `errors` và `traceId` khi có; không phân loại lỗi chỉ bằng câu `title`.
- 400: sửa dữ liệu; 401: kiểm tra phiên đăng nhập; 403: kiểm tra quyền/CSRF;
  404: kiểm tra ID và phạm vi; 409: tải lại trạng thái/version trước khi gửi tiếp;
  413: giảm kích thước file; 422: bổ sung yêu cầu nghiệp vụ còn thiếu;
  503: kiểm tra dịch vụ/cấu hình phụ thuộc. Mã cụ thể tùy API.
- 200/202 không đồng nghĩa AI đã bóc tách đầy đủ hoặc tác vụ nền đã hoàn thành.

Nguồn: `src/BuildingBlocks/WardMate.SharedKernel/Web/`, IAM API `Security/`,
IAM Infrastructure `Security/JwtOptions.cs`, Workflow API `WorkflowAccessMiddleware.cs`.

## 2. IAM — Tài khoản, hồ sơ cá nhân và RBAC

### IAM-01 — Đăng ký và đăng nhập

- Username bắt buộc, tối đa 100 ký tự, chỉ chữ không dấu, số, `_`, `.` và `-`.
- Email bắt buộc, đúng định dạng, tối đa 255 ký tự. Username/email phải không trùng.
- Mật khẩu đăng ký tối thiểu 8 ký tự, ít nhất một chữ hoa và một dấu câu/ký hiệu.
  Tối đa 72 byte UTF-8; 72 byte không đồng nghĩa 72 ký tự tiếng Việt.
- Validator hiện không bắt buộc thêm chữ thường hoặc chữ số. Không báo cho FE rằng
  hai điều kiện này đã được BE kiểm tra.
- Họ tên bắt buộc, tối đa 255 ký tự. Đăng ký tạo hồ sơ và gán REGISTERED_CITIZEN.
- Mật khẩu lưu bằng BCrypt với work factor 12, không lưu plaintext; việc xác minh dùng hash.
- Đăng nhập yêu cầu username/email không rỗng, tối đa 255; mật khẩu không rỗng,
  tối đa 72 byte. Tài khoản phải tồn tại, đang hoạt động và mật khẩu khớp.
- Tạo tài khoản Front Desk dùng lại các kiểm tra thông tin đăng ký này.
- **IAM-01a (10/11/2026) — Chống dò mật khẩu:** (1) Theo tài khoản: sai `Login:MaxFailures` lần (mặc định 10, giới hạn 3–100)
  trong `Login:WindowMinutes` phút (mặc định 15, 1–1440) tính từ lần sai đầu → mọi lần đăng nhập tiếp theo của tài khoản
  đó đến hết cửa sổ trả 429 `iam.login_locked` (kể cả đúng mật khẩu, không chạy BCrypt). Username và email của cùng
  người dùng chung một bộ đếm; chuỗi đăng nhập không khớp tài khoản nào được đếm theo chuỗi đó. Đăng nhập đúng trước
  ngưỡng, hoặc đổi mật khẩu bằng OTP (`password-otp/verify-and-change`) thì xóa bộ đếm. (2) Theo IP:
  `POST /api/v1/auth/login` tối đa `Login:MaxRequestsPerMinutePerIp` (mặc định 30, 5–1000)/phút → 429
  `iam.login_rate_limited`, `Retry-After: 60`. IP lấy phần tử đầu của `X-Forwarded-For` do gateway đặt (`CallerIp`),
  không phải IP gateway/ingress; policy `password-otp` cũng đổi sang khóa này. **Giới hạn:** bộ đếm theo tài khoản
  nằm trong bộ nhớ từng replica (khởi động lại thì mất; nhiều replica đếm riêng), theo dõi tối đa 100.000 khóa —
  vượt thì khóa mới không được đếm (có log cảnh báo), chỉ còn giới hạn IP. Kẻ gian biết username có thể cố ý làm khóa
  tài khoản người khác tối đa 15 phút; người dùng gỡ bằng quên mật khẩu. Client gọi thẳng IAM (không qua gateway) có
  thể giả `X-Forwarded-For` để né giới hạn IP, nhưng không né được bộ đếm theo tài khoản. Nguồn: `LoginHandler.cs`,
  `Infrastructure/Security/LoginThrottle.cs`, `PasswordOtpService.Verify`, IAM `Program.cs`, `AuthController.Login`,
  `SharedKernel/Web/CallerIp.cs`.

### IAM-02 — Refresh và logout

- Refresh token sinh ngẫu nhiên bảo mật; database lưu digest SHA-256 để đối chiếu.
- Token phải tồn tại, chưa hết hạn/chưa thu hồi, tài khoản còn hợp lệ.
  Rotation thu hồi token cũ trước khi dùng token mới.
- Không dùng cùng refresh token cho nhiều request refresh đồng thời; có thể chỉ một
  request thành công. FE nên dùng một luồng refresh dùng chung.
- Command refresh/revoke yêu cầu token không rỗng, tối đa 500 ký tự.
- Logout thu hồi refresh token phiên hiện tại và xóa cookie. Không mặc định là
  đăng xuất mọi thiết bị hoặc vô hiệu hóa tức thì mọi access token ở mọi service.

### IAM-03 — Hồ sơ cá nhân

- FullName bắt buộc, tối đa 255; IdentityNumber tối đa 20, không trùng nếu có giá trị.
- PhoneNumber tối đa 20; khi có giá trị chỉ gồm số, khoảng trắng, ngoặc, dấu gạch ngang
  và dấu `+` ở đầu. Đây không phải cùng validator điện thoại Việt Nam của E-Form.
- Gender tối đa 10 ký tự. Validator này không giới hạn thành danh sách Nam/Nữ cụ thể.
- DateOfBirth không được sau ngày hiện tại tính UTC+07:00.
- PermanentAddress và TemporaryAddress tối đa 4.000 ký tự mỗi trường.
- Mỗi user có tối đa một profile. Đăng ký đã tạo profile; POST lại có thể xung đột.
  PUT dùng để sửa; xóa profile không xóa account, role hoặc thông tin đăng nhập.
- Người dân quản lý profile của mình; API quản trị phải qua phạm vi quản lý tài khoản.
- Danh sách profile/user/account: page từ 1 đến 1.000.000, pageSize từ 1 đến 100
  tại các validator tương ứng.

### IAM-04 — Admin, Manager và phường

- IT_ADMIN đang hoạt động và có quyền quản trị IAM được quản lý toàn hệ thống.
- Manager phải có phường; chỉ quản lý người khác cùng phường có FRONT_DESK_OFFICER,
  không có role ngoài FRONT_DESK_OFFICER/REGISTERED_CITIZEN.
- Phường của người quản lý lấy từ database, không tin phường tự khai trong request/JWT.
- Manager được tạo Front Desk trong phường của mình, cấp/thu hồi role Front Desk
  trong phạm vi cho phép; không cấp IT_ADMIN/MANAGER hay tự đổi phường.
- Admin quản lý gán phường. Mã phường bắt buộc, tối đa 50, chỉ chữ không dấu/số/`_`/`-`,
  được chuẩn hóa và không trùng; tên phường bắt buộc, tối đa 255.
- Không khóa hoặc gỡ role của IT_ADMIN hoạt động cuối cùng. Các kiểm tra bảo vệ
  quản trị không được bỏ qua chỉ vì FE đã ẩn nút thao tác.
- Khóa tài khoản thu hồi refresh token. Việc kiểm tra lại access context giúp
  Workflow chặn quyền cũ; không suy rộng rằng mọi service đều kiểm tra live giống nhau.

### IAM-05 — Danh sách và lĩnh vực phụ trách

- Tìm kiếm user hỗ trợ các trường theo API directory (username, email, họ tên, CCCD; từ 08/11 có username và bỏ `@` ở đầu từ khóa); Search tối đa 255,
  Role/WardCode tối đa 50; AssignedCategory nếu có phải lớn hơn 0.
- Gán danh mục nhận mảng không null, tối đa 100 ID dương và không trùng.
- Bộ lọc phường không mở rộng quyền của Manager sang phường khác.
- AssignedCategories dùng cho thông tin/lọc cán bộ; không coi nó là hàng rào đã
  kiểm tra mọi thao tác hồ sơ theo lĩnh vực. Phạm vi phường/người thụ lý vẫn độc lập.
- **IAM-05a (09/11/2026, BE-G):** danh bạ `GET /api/v1/manager/officers` và `GET /api/v1/admin/users` trả `permissions[]` của từng người được liệt kê (UserRoles → Role → RolePermissions → PermissionCode, bỏ trùng, rỗng thì `[]`), trong cùng một câu SQL (LEFT JOIN LATERAL, không truy vấn riêng từng người). Không dùng quyền của người gọi. Quyền đọc, phạm vi phường, phân trang, bộ lọc giữ nguyên. Workflow dùng trường này để xét `workflow.assign` (gợi ý và phân công tay) và `workflow.consultation.respond` (tham vấn); trước bản sửa IAM không trả trường này nên Workflow chặn mọi cán bộ (`ASSIGN_PERMISSION_MISSING`, 422 `specialist_ineligible`). Workflow `DispatchDirectory` coi `permissions` null là dữ liệu IAM không hợp lệ (lỗi kết nối IAM, thường 503) thay vì âm thầm chặn. Nguồn: `IAM.Application/Accounts/UserDirectory.cs`, `IAM.Infrastructure/Persistence/UserDirectory.cs`, `ApplicationWorkflow.Infrastructure/DispatchDirectory.cs`.

### IAM-06 — Quản lý role và permission

- RoleName bắt buộc, tối đa 50; bắt đầu bằng chữ không dấu, sau đó chữ/số/`_`.
  Khi lưu được trim và chuyển chữ hoa. Description tối đa 2.000 ký tự.
- RoleId/PermissionId phải dương; user/actor ID không được rỗng ở command tương ứng.
- Không đổi tên hoặc xóa năm role hệ thống. Role tùy chỉnh đã gán cho user không được xóa.
- Không thu hồi `iam.manage` khỏi IT_ADMIN. Không gỡ IT_ADMIN cuối cùng đang hoạt động.
- **IAM-06a (08/11/2026):** mỗi tài khoản chỉ có một vai trò. Gán thêm vai trò cho tài khoản đã có vai trò khác → 409 `iam.single_role_required`; đổi vai trò dùng `PUT /api/v1/rbac/users/{userId}/role` (thu hồi và gán trong cùng giao dịch, audit `role.replaced`). Không tự đổi vai trò của chính mình → 409 `iam.self_role_change`; không đổi IT_ADMIN cuối cùng → 409 `iam.last_admin`.
- **IAM-06b (08/11/2026):** không gán IT_ADMIN qua API gán/đổi vai trò → 409 `iam.admin_role_protected`. Tài khoản IT_ADMIN mới chỉ tạo bằng thao tác vận hành (SQL/seed) được chủ dự án duyệt.
- Giới hạn: quy tắc một vai trò chỉ chặn ở API RBAC; tài khoản cũ đã có nhiều vai trò giữ nguyên đến khi được đổi; các luồng tạo tài khoản (đăng ký, tạo Manager/PM/Front Desk) vốn chỉ gán một vai trò.
- Không tạo liên kết role/permission trùng; cấp lại hoặc thu hồi liên kết đã ở đúng
  trạng thái được xử lý idempotent. Thay đổi RBAC có audit.
- Danh sách role/audit: page 1..1.000.000, pageSize 1..100.

Nguồn: IAM Application `Validation/AuthValidators.cs`, `Profiles/ProfileValidators.cs`,
`Accounts/`, `Rbac/`; Infrastructure `Persistence/ManagementScope.cs`,
`StaffAdministration.cs`, `AccountStore.cs`, `IdentityStore.cs`.

## 3. Procedure Catalog — Thủ tục và checklist mẫu

### PROC-01 — Thông tin thủ tục

- CategoryId phải dương và tồn tại. ProcedureCode bắt buộc, tối đa 100 (50 trước 10/11/2026, PROC-05a), không trùng.
- Title bắt buộc (không rỗng sau trim), tối đa 1.000 (500 trước 10/11/2026, PROC-05a); từ 09/11/2026 bỏ luật tối thiểu 10 ký tự (PROC-01b). IssuingAuthority, ExecutingAgency tối đa 10.000 (cột text).
- LevelOfImplementation tối đa 255 (50 trước 10/11/2026), được null từ 09/11/2026 (PROC-01b).
- TargetAudience, FeeSummary, ProcessingTimeSummary tối đa 10.000 (cột text, 255 trước 10/11/2026), đều được null (PROC-01b). Tóm tắt trống mà có `submissionMethods` thì BE tự sinh (PROC-01a); không có cách nộp thì lưu null.
- PROC-01a — Tự sinh tóm tắt (ProcedureSummaries.cs, áp dụng tạo/sửa/publish bản nháp/rollback qua `ProcedureInput.ApplyTo`): lệ phí mọi cách nộp = 0 → "Miễn phí"; cùng mức → "10.000 VND"; khác mức → "10.000 – 20.000 VND" (nhóm theo `feeUnit`, nối bằng "; "). Thời hạn mọi cách nộp = 0 → "Trong ngày"; còn lại "7 ngày" hoặc "3 – 7 ngày". Tóm tắt do người nhập gửi lên luôn được giữ nguyên. Giá trị mặc định cũ "Miễn phí"/"1 ngày" khi client bỏ trường đã bỏ. Kết quả giải quyết (`contentPayload.results`) không bắt buộc, cho phép mảng rỗng.
- PROC-01b (09/11/2026) — Trường bắt buộc tối thiểu: chỉ `categoryId` (>0, tồn tại), `procedureCode` (không rỗng, ≤50, duy nhất), `title` (không rỗng, ≤500). Mọi trường khác được null hoặc để trống: chuỗi chỉ có khoảng trắng lưu thành null; `contentPayload` null hoặc các danh sách `cases`/`submissionMethods`/`legalReferences`/`results` null được lưu thành object/mảng rỗng; phần tử có gửi lên vẫn được kiểm (ví dụ cách nộp phải có tên, số không âm; kết quả không được là chuỗi rỗng). Áp dụng cho tạo, sửa, publish bản nháp (DraftPayloadRequirements chỉ còn bắt buộc 3 trường), rollback. DB: migration `20261109093503_ProcedureOptionalFields` bỏ NOT NULL và DEFAULT của `level_of_implementation`, `target_audience`, `fee_summary`, `processing_time_summary` (SQL `docs/sql/catalog-procedure-optional-fields.sql`); dữ liệu cũ giữ nguyên. Lọc theo cấp thực hiện bỏ qua thủ tục có cấp null. Nguồn: `ProcedureInput.cs`, `ProcedureInputValidator.cs`, `ProcedureSummaries.cs`, `DraftPayloadRequirements.cs`, `ProcedureConfiguration.cs`, DTO trong `Application/DTOs`.
- PROC-LEGAL-01 (23/11/2026) — Căn cứ pháp lý 2 hoặc 4 cột: mỗi phần tử `contentPayload.legalReferences` có `documentNumber` (Số ký hiệu, ≤ 255), `documentName` (Trích yếu, ≤ 10.000), `issueDate` (DateOnly), `authority` (Cơ quan ban hành, ≤ 10.000); cả 4 đều nullable. Điều kiện: mỗi dòng có ít nhất số ký hiệu hoặc trích yếu, nếu không 400 `ContentPayload.LegalReferences`. Khi lưu (tạo, sửa, xuất bản), chuỗi rỗng/khoảng trắng → null, cắt khoảng trắng hai đầu. AI bóc tách: `issueDate`, `authority` thiếu không sinh cảnh báo; ngày dạng dd-MM-yyyy, dd/MM/yyyy, d-M-yyyy, dd.MM.yyyy đổi thành yyyy-MM-dd, ngày không đọc được → null kèm cảnh báo; prompt phân biệt bảng 4 cột và 2 cột. Không đổi schema DB (JSONB). Nguồn: `LegalReferenceDetail.cs`, `ProcedureInput.NormalizedContent`, `ProcedureInputValidator.ValidateContent`, AIOCR `ProcedureAiContract.LegalDate/Normalize`, `AzureProcedureDocumentExtractor` (prompt); test `LegalReferenceTests`.
- PROC-03b bổ sung (09/11/2026): cột `is_active` giữ DEFAULT true cho SQL thủ công nhưng EF cấu hình `ValueGeneratedNever`; trước bản sửa này EF bỏ qua giá trị `false` khi tạo nên DB tự điền true — bản `catalog-20261109-02` đang chạy vẫn tạo thủ tục công khai dù gửi `isActive=false`.
- OriginalPdfUrl có thể null; nếu có phải HTTPS tuyệt đối, không chứa user/password,
  tối đa 500 ký tự. PdfFileName tối đa 255.
- PROC-01c (10/11/2026) — Giữ PDF khi sửa: PUT `/procedure-manager/procedures/{id}` và publish đè thủ tục đã có
  (POST `/procedure-manager/procedures/publish`) gửi `originalPdfUrl = null` thì giữ `originalPdfUrl` và `pdfFileName`
  hiện tại. Gửi URL khác thì thay; gửi lại đúng URL hiện tại mà `pdfFileName = null` thì giữ tên file cũ. Tạo mới và
  rollback vẫn gán đúng giá trị gửi/snapshot. Không có cách xóa liên kết PDF qua PUT; thay PDF dùng API 32a.
  Nguồn: `ProcedureInput.ApplyTo(keepSourceWhenMissing)`, `UpdateProcedureCommandHandler`, `PublishReviewedProcedureHandler`.
- ContentPayload không null; DecisionNumber trong payload tối đa 255 (100 trước 10/11/2026).
- Cases, SubmissionMethods, LegalReferences, Results không null; dùng `[]` khi không có.
- Mỗi case có mã, tên và danh sách bước; từ 10/11/2026 (PROC-05e) bước chỉ cần tên hoặc nội dung, thứ tự 0/không gửi thì BE tự đánh số.
- CaseCode duy nhất, tối đa 100 ký tự, không có khoảng trắng đầu/cuối.
- Phương thức nộp phải có tên; phí và số ngày được null từ 10/11/2026 (PROC-05b), có gửi thì không âm.
  Căn cứ pháp lý không chứa phần tử null; kết quả không chứa chuỗi rỗng.
- Việc qua validator không chứng minh nội dung đúng quy định pháp luật.

### PROC-02 — Checklist và biểu mẫu trong thủ tục

- Mỗi checklist có ChecklistId (tối đa 255), ItemName không rỗng, tối đa 10.000 ký tự (255 trước 10/11/2026, PROC-05a).
  ChecklistId duy nhất trong thủ tục, không dư khoảng trắng đầu/cuối; tối đa 500 mục.
- SubmissionType: `NOP` hoặc `XUAT_TRINH`.
- DocumentCopyType: `ORIGINAL`, `CERTIFIED_COPY`, `REGULAR_COPY` hoặc `null` (từ 09/11/2026), thêm `OTHER` từ 10/11/2026 (PROC-05d).
- PROC-02a (09/11/2026) — Nhiều loại bản cho một giấy tờ: `copyRequirements: [{ documentCopyType, quantity }]`, tối đa 3 dòng, mỗi loại một dòng, số lượng 1–100; sai → 400 `validation.failed`. BE đồng bộ khi lưu (`ProcedureInput.NormalizedChecklist`, áp dụng tạo/sửa/publish bản nháp/rollback và API cập nhật checklist): 1 dòng → `documentCopyType`/`quantity` theo dòng đó; ≥2 dòng → `documentCopyType = null`, `quantity` = tổng; không gửi `copyRequirements` mà có `documentCopyType` → sinh 1 dòng tương ứng. JSONB, không migration; `copyRequirements` null không được ghi ra JSON. **Giới hạn:** Workflow chỉ chụp `documentCopyType`/`quantity` vào checklist hồ sơ, nên với giấy tờ nhiều loại bản Workflow chỉ kiểm tổng số bản (mọi loại), không kiểm từng loại; FE lấy chi tiết loại bản từ Catalog. AIOCR (chatbot) hiển thị "01 bản chính + 01 bản sao" và tên trường hợp thay cho mã.
- PROC-02b (10/11/2026) — Không âm thầm bỏ thay đổi: dòng có `copyRequirements` hợp lệ mà body **có gửi**
  `documentCopyType` khác null khác giá trị suy ra (1 dòng → loại của dòng; ≥2 dòng → null), hoặc **có gửi** `quantity`
  khác tổng các dòng → 400 `validation.failed` (khóa `checklistSchema[i].copyRequirements`). Bỏ trống hai trường,
  gửi `documentCopyType: null`, hoặc gửi lại nguyên dòng đọc từ GET đều hợp lệ. Áp dụng tạo, sửa, publish và API cập
  nhật checklist (cùng validator). BE nhận biết "có gửi" bằng cờ trong setter của `ChecklistItemSchema` (không lưu DB,
  không migration). Nguồn: `ChecklistItemSchema.ConflictsWithCopyRequirements`, `ProcedureInputValidator`.
- Trường hợp (`contentPayload.cases`): bắt buộc `caseCode` (duy nhất, ≤100) và `caseName` (≤10.000 từ 10/11/2026, trước đó 500); `steps` được null/rỗng từ 09/11/2026, bước có gửi phải có tên hoặc nội dung (PROC-05e). `caseCode` của checklist/biểu mẫu phải thuộc danh sách trường hợp.
- Quantity > 0. IsMandatory quy định mục bắt buộc; CaseCode chỉ phạm vi áp dụng.
- FormDefinition yêu cầu FormCode/FormName; FormType là `ONLINE_INTERACTIVE` hoặc
  `DOCX_TEMPLATE`; Quantity > 0. FormTemplateId là ID liên service DocumentForm.
- FormCode tối đa 255, FormName tối đa 10.000 (255 trước 10/11/2026); FormCode không dư khoảng trắng đầu/cuối.
  FormTemplateId có thể null nhưng không được Guid.Empty.
- CaseCode của checklist/form nếu có phải thuộc Cases. Mã form không được trùng trong
  cùng case hoặc trùng giữa form dùng chung và form theo case. Cùng mã form ở hai case
  riêng biệt vẫn hợp lệ vì một hồ sơ chỉ chọn một case.
- API PUT checklist chuyên biệt nhận danh sách đầy đủ: mảng không null, tối đa 500;
  `[]` là xóa hết checklist. Thứ tự mảng là thứ tự hiển thị.
- API này yêu cầu ExpectedUpdatedAt, DecisionNumber không rỗng/tối đa 255 (100 trước 10/11/2026) và EffectiveDate. Body tối đa 4 MB.
- ChecklistId tại API này tối đa 255, không dư khoảng trắng đầu/cuối, không trùng;
  CaseCode nếu có phải thuộc Cases của thủ tục.
- Nếu ExpectedUpdatedAt cũ: 409 `procedure.concurrent_update`, tải lại trước khi sửa.
- Sửa checklist lưu snapshot bản cũ và tạo version tiếp theo; không sửa checklist
  đã sao chép vào hồ sơ công dân.
- Kiểm tra ID checklist trùng/độ dài/số lượng/case được dùng chung cho create,
  update, publish và API checklist chuyên biệt. ExpectedUpdatedAt vẫn là yêu cầu riêng
  của API checklist; không suy rộng rằng mọi đường cập nhật đều dùng concurrency token đó.

### PROC-03 — Version, xuất bản, trạng thái và khôi phục

- Tạo thủ tục sinh version 1. PROC-03b (09/11/2026): `IsActive` lấy từ trường `isActive` của body tạo, mặc định `false` (ẩn); trước đây luôn `true`. Chỉ thủ tục active hiện ở API công khai. Sửa (PUT) và rollback không đổi IsActive; bật/tắt qua API status. Nguồn: `CreateProcedureInput` (ProcedureInput.cs), `CreateProcedureCommandHandler`.
- Cập nhật chụp trạng thái trước thay đổi vào version tiếp theo, rồi cập nhật bản hiện tại.
  Cặp ProcedureId/VersionNumber phải duy nhất.
- Publish bản đã đối soát upsert theo ProcedureCode trong transaction: chưa có thì tạo,
  đã có thì lưu snapshot cũ và cập nhật. Không được hiểu mọi snapshot đều là “bản mới sau sửa”.
- Với bản đã tồn tại, không mặc định publish sẽ bật lại thủ tục đã tắt; quản lý trạng thái riêng.
- Rollback yêu cầu version > 0, Reason bắt buộc/tối đa 4.000, DecisionNumber bắt buộc/
  tối đa 255 (100 trước 10/11/2026), EffectiveDate. Khôi phục giữ lịch sử, không xóa các version đã có.
- Tắt thủ tục ngăn tiếp nhận hồ sơ mới; không tự hủy hồ sơ đã tạo.
- Danh mục: tên bắt buộc/tối đa 255, mô tả tối đa 4.000; không xóa danh mục còn thủ tục sử dụng.
  Tên sau trim không được trùng không phân biệt hoa/thường qua luồng quản trị.
  Rollback bị chặn nếu snapshot sai, danh mục cũ không còn hoặc mã bị thủ tục khác dùng.
- PROC-03a (09/11/2026) — Gắn PDF gốc cho thủ tục có sẵn: `POST /api/v1/procedure-manager/procedures/{id}/source` (policy `procedure.update`, multipart `file`). PDF phải có chữ ký `%PDF-`, tên đuôi .pdf tối đa 255 ký tự, dung lượng 5 byte–20 MB, nếu không trả 400 `draft.invalid_pdf`; thiếu cấu hình Blob → 503 `draft.storage_not_configured`; thủ tục không tồn tại → 404 `procedure.not_found`. File lưu container riêng tư `procedure-sources` dưới dạng bản nháp trạng thái `Published` trỏ tới thủ tục; trước khi đổi `originalPdfUrl`/`pdfFileName` lưu một version snapshot (ngày hiệu lực = hôm nay, số quyết định hiện tại). Gắn lại thì thay PDF, PDF cũ vẫn mở được qua nguồn của version cũ. Upload Blob trước DB: lỗi DB để lại blob mồ côi (chưa dọn tự động). Từ 10/11/2026 PUT thiếu `originalPdfUrl` giữ PDF hiện tại (PROC-01c); trước đó PUT ghi đè theo body làm mất liên kết. Nguồn: `ProcedureManagerController.AttachSource`, `ProcedureDraftService.AttachSource`.
- PROC-UNPUBLISH-01 (12/11/2026) — Xuất bản tách khỏi công khai: publish bản nháp tạo thủ tục mới `IsActive=false`
  (publish đè thủ tục đã có không đổi IsActive). Cột `procedures.first_published_at` gán lần đầu IsActive thành true (tạo tay
  với `isActive=true`, hoặc PATCH status), không đổi về sau; migration `ProcedureUnpublish` gán cho mọi thủ tục có sẵn =
  `COALESCE(updated_at, created_at, now())` (SQL `docs/sql/catalog-procedure-unpublish.sql`). `POST .../{id}/unpublish`
  (policy `procedure.publish`) chỉ khi `IsActive=false` và `first_published_at IS NULL`, ngược lại 409 `procedure.already_public`;
  khóa dòng `FOR UPDATE`, xóa cứng `procedure_versions` rồi `procedures`, bản nháp `PublishedProcedureId = id` → `NeedsReview`,
  bỏ liên kết. Blob PDF thuộc bản nháp nên giữ; xóa bản nháp sau đó dọn file. Không ảnh hưởng hồ sơ (thủ tục chưa công khai
  thì không tạo được hồ sơ) hay tri thức chatbot (chỉ đồng bộ thủ tục active). Nguồn: `Procedure.CanUnpublish`,
  `ProcedureDraft.ReturnToReview`, `ProcedureAdministration.Unpublish`, `PublishReviewedProcedureCommand`, `ProcedureCommandHandlers`.
- PROC-03c (10/11/2026) — Xem PDF hiện tại ở màn quản trị: `GET /api/v1/procedure-manager/procedures/{id}/source`
  (policy `procedure.source.read`) trả link SAS 10 phút của PDF gắn qua hệ thống kể cả khi thủ tục đang ẩn. API công
  khai `GET /api/v1/procedures/{id}/source` vẫn chỉ phục vụ thủ tục `isActive = true`. Cả hai chỉ ký blob của bản nháp
  `Published` có `originalPdfUrl` trùng thủ tục; URL nhập tay bằng PUT không được ký → 404 `draft.source_not_found`.
  Nguồn: `ProcedureManagerController.CurrentSource`, `ProcedureDraftService.PublishedReadUrl(includeInactive)`,
  `DraftPersistence.FindPublishedDraftId`.

### PROC-04 — Tra cứu

- Public chỉ trả thủ tục đang hoạt động. Không cho client dùng IsActive=false để vượt lọc.
- Manager có thể lấy cả hai trạng thái hoặc lọc một trạng thái theo quyền.
- PageNumber > 0; PageSize public 1..50, manager 1..100; offset không vượt int.MaxValue.
- Keyword tối đa 255; LevelOfImplementation tối đa 255; CategoryId nếu có phải dương. Từ 10/11/2026 keyword tìm cả `contentPayload.keywords`, lọc cấp khớp một cấp trong danh sách ngăn bởi ", " (PROC-05c).
- SortBy chỉ Title, ProcedureCode, UpdatedAt, CreatedAt, LevelOfImplementation
  (không phân biệt hoa/thường); không nhận tùy ý biểu thức SQL.
- Danh sách thu gọn không thay thế API chi tiết chứa nội dung JSONB/checklist/forms.
- Tra danh sách form qua Procedure: page 1..1.000.000, pageSize 1..100, SearchCode tối đa 100.

### PROC-05 — Mô hình thủ tục linh hoạt theo khung Cổng DVC (BE-H, 10/11/2026)

- **PROC-05a — Độ dài và trần chống lạm dụng.** `title` ≤ 1.000; `procedureCode` ≤ 100; `levelOfImplementation` ≤ 255;
  `decisionNumber` (payload, PUT, rollback, API checklist) ≤ 255. Trường một dòng ≤ 10.000 ký tự: `issuingAuthority`,
  `executingAgency`, `targetAudience`, `feeSummary`, `processingTimeSummary`, `checklistSchema[].itemName`, `quantityText`,
  `formDefinitions[].formName`, `caseName`, tên cách nộp, `feeText`, `processingTime.text`, `procedureType`, mỗi phần tử
  danh sách. Văn bản nhiều dòng trong `contentPayload` (`requirements`, `description`, `stepsText`, nội dung bước, nội
  dung mục mở rộng, `note`, `conditionNote`) không giới hạn từng trường. Tổng `contentPayload + checklistSchema +
  formDefinitions` (JSON) ≤ 500.000 ký tự; vượt → 400 `validation.failed`, khóa `contentPayload`. Danh sách tối đa 100
  phần tử; `fees` ≤ 100/cách nộp; `formCodes` ≤ 20/giấy tờ; `additionalSections` ≤ 50, tiêu đề ≤ 255. Cột DB: các
  trường mô tả chuyển `text`, `title varchar(1000)`, `procedure_code varchar(100)`, `level_of_implementation
  varchar(255)`, `procedure_versions.decision_number varchar(255)` (migration `ProcedureFlexibleContent`, SQL
  `docs/sql/catalog-procedure-flexible-content.sql`). Tóm tắt tự sinh không còn cắt 255.
- **PROC-05b — Phí và thời hạn.** `submissionMethods[].feeAmount` và `estimatedDays` được null. Thêm `caseCode` (phải
  thuộc `cases`), `fees[]` (`kind` PHI | LE_PHI | null, `amount` ≥ 0, `percent` 0–100, `unit` ≤ 50, mặc định VND,
  `description`, `caseCode`), `feeText`, `processingTime` (`value` ≥ 0, `unit` WORKING_DAY | DAY | HOUR | MINUTE | null,
  `text`). BE suy ra trường cũ: có `fees` có số tiền → `feeAmount` = mức nhỏ nhất; `processingTime` đơn vị DAY/WORKING_DAY
  có `value` → `estimatedDays` = `value`. Tóm tắt tự sinh: mỗi cách nộp ưu tiên văn bản (`feeText` / `processingTime.text`),
  rồi số (`fees` / `processingTime`), rồi trường cũ; gộp khoảng min–max theo đơn vị, % ghi riêng, văn bản nối bằng "; ";
  mọi mức bằng 0 → "Miễn phí"; mọi thời hạn 0 ngày → "Trong ngày"; không có dữ liệu → null.
- **PROC-05c — Thông tin chung.** `contentPayload` thêm `procedureType`, `levels[]`, `competentAuthorities[]`,
  `executingAgencies[]`, `authorizedAgencies[]`, `coordinatingAgencies[]`, `requirements`, `receivingAddresses[]`,
  `resultDetails[]` (`name` bắt buộc, `code` ≤ 255, `validity`, `note`), `keywords[]`, `description`. Đều tuỳ chọn; phần
  tử rỗng bị bỏ, danh sách rỗng và chuỗi khoảng trắng lưu null; **trường null bị bỏ khỏi JSON response**. BE suy ra: trường
  cũ trống thì `levelOfImplementation` = `levels` nối ", " (cắt 255), `issuingAuthority` = `competentAuthorities` nối "; ",
  `executingAgency` = `executingAgencies` nối "; ", `receivingAddress` = `receivingAddresses` nối "; "; có `resultDetails`
  thì `results` = danh sách `name` (ghi đè). `keywords` lưu thêm vào cột `search_keywords` để tham số `keyword` của API
  danh sách tìm được; lọc `levelOfImplementation` khớp nguyên chuỗi hoặc một cấp trong danh sách ngăn bởi ", ".
- **PROC-05d — Thành phần hồ sơ.** `checklistSchema[]` thêm `quantityText`, `note`, `formCodes[]`; `documentCopyType` và
  `copyRequirements[].documentCopyType` nhận thêm `OTHER` (copyRequirements tối đa 4 dòng). Mỗi mã trong `formCodes` phải
  là `formDefinitions[].formCode` dùng chung (caseCode null) hoặc cùng `caseCode` với giấy tờ, không trùng, không rỗng,
  không khoảng trắng đầu/cuối; sai → 400 `validation.failed` nêu mã giấy tờ và mã mẫu. Một mẫu được gắn vào nhiều giấy tờ.
- **PROC-05e — Trình tự.** `stepsText` (nguyên văn, giữ xuống dòng), `commonSteps[]` (bước chung, thủ tục không chia
  trường hợp), `cases[].steps` giữ nguyên. Mỗi bước chỉ cần `stepName` hoặc `actionDetails`; `stepOrder` 0/không gửi thì
  BE đánh theo vị trí (bắt đầu 1); âm → 400.
- **PROC-05f — Mục mở rộng.** `additionalSections[]` `{ title, content }`, tối đa 50, `title` bắt buộc ≤ 255; trả đúng thứ tự.
- **Giới hạn:** Workflow, Analytics, AIOCR được sửa cùng đợt (WF-01a, KB-01a, AI-02a); deploy Workflow và Analytics trước
  hoặc cùng Catalog. Validator không kiểm nội dung đúng pháp luật. `formCodes` trỏ tới mẫu có `caseCode` khác bị chặn.
- **Nguồn:** `ProcedureLimits.cs`, `ProcedureInputValidator.cs`, `ProcedureInput.cs` (`NormalizedContent`, `ApplyTo`),
  `ProcedureSummaries.cs`, `ProcedureRepository.Search`, Domain `JsonModels/*`, `Procedure.SearchKeywords`, migration
  `20261110031929_ProcedureFlexibleContent`.

Nguồn: ProcedureCatalog Application `Management/ProcedureInputValidator.cs`,
`ProcedureChecklist.cs`, `AdministrationRequests.cs`, `Queries/` và Infrastructure `Persistence/`.

## 4. Bản nháp PDF và AI/OCR

### DRAFT-01 — Upload, preview và lưu bản nháp

- Preview đọc thử không thay thế thao tác lưu draft. Upload draft cần Blob được cấu hình;
  thiếu lưu trữ trả 503 `draft.storage_not_configured`.
- Upload nhận PDF tên tối đa 255, đuôi `.pdf`, chữ ký `%PDF-`, dung lượng tối đa 20 MiB.
  Tên được bỏ phần đường dẫn trước khi lưu; không dùng đường dẫn client làm vị trí storage.
- Bật extraction: trả draft `Queued`; đây là chấp nhận vào hàng đợi, chưa có kết quả cuối.
  Tắt extraction: `NeedsReview` để nhập thủ công.
- Lấy lại draft bằng ID để biết trạng thái/kết quả; không dùng payload rỗng lúc Queued để publish.
- Save nhận JSON object tối đa 500.000 ký tự; chỉ trạng thái NeedsReview/Failed được sửa.
- Save/retry/publish yêu cầu revision hiện tại. Revision cũ hoặc trạng thái không phù hợp:
  409 `draft.conflict`; tải lại dữ liệu, tránh ghi đè thay đổi của người khác.
- Retry chỉ từ Failed và extraction đang bật. Save bản Failed chuyển về NeedsReview.
- Publish yêu cầu Confirmed=true, NeedsReview, đúng revision, đủ dữ liệu và qua validator
  thủ tục; URL/tên PDF lấy từ draft trên server. Thành công chuyển Published, gắn ProcedureId.
- PDF nguồn private được lấy qua API cấp URL có hạn; không lưu SAS như URL vĩnh viễn.
  Không có nguồn đã upload tương ứng có thể trả 404 dù thủ tục vẫn tồn tại.
- Xóa draft chỉ khi NeedsReview, Failed, Queued hoặc đang Deleting; chặn draft đang
  xử lý/đã publish hoặc PDF còn được procedure/version sử dụng. Ghi trạng thái Deleting
  trước khi xóa Blob; lỗi storage không cho tái sử dụng bản nháp như bình thường.

### AI-01 — Đọc tài liệu và giới hạn

- AIOCR nội bộ yêu cầu service key đã cấu hình, tối thiểu 32 ký tự; không đưa key cho FE.
- PDF tối đa 20 MiB, từ 1 đến 100 trang, văn bản đọc được tối đa 100.000 ký tự.
  Vượt giới hạn yêu cầu tách tài liệu, không âm thầm bỏ phần cuối.
- Ưu tiên đọc lớp chữ PDF. Trang ít chữ, có ký tự hỏng hoặc ảnh được cảnh báo;
  đọc lớp chữ không chứng minh đã đọc mọi chữ trong ảnh/bảng.
- OCR fallback chỉ chạy nếu bật và cấu hình nhà cung cấp đầy đủ.
- UseAI=false vẫn có thể đọc extractedText nhưng payload cần nhập thủ công.
- AI hỗ trợ cấu hình Gemini/AzureOpenAI; key, model/deployment phải đúng môi trường.
  Không tự thay billing/model để xử lý hết hạn mức.

### AI-02 — Hợp đồng đầu ra và lỗi nhà cung cấp

- Gửi JSON Schema cho AI; kiểm tra/chuẩn hóa payload và warnings sau khi nhận.
- Chỉ nhận kết quả hoàn tất (`finish_reason=stop`), payload JSON object;
  nội dung JSON AI tối đa 500.000 ký tự. Không nối đoán phần JSON bị cắt.
- HTTP 502/503/504 thử lại có giới hạn, tối đa ba lượt trong vòng gọi hiện tại;
  lỗi cấu trúc được thử lại khi còn lượt theo điều kiện trong code.
- Khi map AI thất bại trong luồng đọc chữ, giữ extractedText và cảnh báo để đối soát
  thủ công. Lỗi file, giới hạn hoặc hủy request không được cam kết luôn trả payload thành công.
- Thiếu trường không được xem là “không cần giấy tờ”. Cán bộ kiểm tra warnings,
  cases, checklist, form và chọn CategoryId thật trước publish.
- AI không có quyền tự quyết định xuất bản hay tự xác nhận tính pháp lý của dữ liệu.
- **AI-02a (10/11/2026, BE-H).** Schema bóc tách thêm các trường phẳng: `procedureType`, `levels`, các loại cơ quan,
  `requirements`, `receivingAddresses`, `keywords`, `description`, `stepsText`; cách nộp `caseCode`, `feeText`,
  `processingTimeText` (BE chuyển thành `processingTime.text`); giấy tờ `quantityText`, `note`, `formCodes`. Không đưa
  `fees[]`, `resultDetails[]`, `commonSteps[]`, `additionalSections[]` vào schema AI (giữ độ sâu lồng như cũ) — cán bộ bổ
  sung tay khi đối soát. Các trường bổ sung null/rỗng không sinh cảnh báo. Prompt yêu cầu bỏ đoạn lặp của bản xuất Cổng
  DVC, chép nguyên văn phí/thời hạn/trình tự/số lượng khi không tách được số, và gắn `formCodes` theo cột "Mẫu đơn, tờ khai".
  Chưa chạy thử với nhà cung cấp AI thật. Nguồn: `ProcedureAiContract.cs`, `AzureProcedureDocumentExtractor.cs`.
- **AI-02b (12/11/2026).** Thành phần hồ sơ chia theo tiêu đề "Trường hợp N:" (vd 1.001939): prompt yêu cầu mỗi tiêu đề là một
  phần tử `cases` (`caseCode` "TH-N" giữ đúng số nguồn, `caseName` nguyên văn, `steps` có thể rỗng) và mọi giấy tờ/mẫu dưới bảng mang
  `caseCode` đó; nối lại ô bảng bị ngắt qua dòng "--- Trang N ---". `steps` rỗng không còn sinh cảnh báo. BE đếm độc lập số tiêu đề
  "Trường hợp N:" trong văn bản nguồn: AI trả ít `cases` hơn hoặc có giấy tờ chưa gắn `caseCode` thì thêm cảnh báo (không tự sửa payload).
  Một dòng giấy tờ có nhiều tệp mẫu (vd 1.014748, Mẫu số 10 và 11) chỉ là MỘT phần tử `checklistSchema` với `formCodes` liệt kê đủ mẫu,
  mỗi tệp vẫn là một `formDefinitions`; mẫu thay thế ("không có nhu cầu thì nộp...") `isMandatory` false. `formName`/`formCode` lấy tên
  tiếng Việt có dấu và số hiệu mẫu từ cột "Tên giấy tờ", không dùng tên tệp mất dấu vô nghĩa. Giới hạn: đây là hướng dẫn cho AI,
  chỉ số trường hợp và việc gắn `caseCode` được BE kiểm tra; chưa chạy thử với AI thật sau thay đổi. Tên biểu mẫu sửa được qua PUT bản nháp
  (BE không ghi đè `formName`); màn hình FE hiện chưa có ô sửa tên. Nguồn: `ProcedureAiContract.cs`, `AzureProcedureDocumentExtractor.cs`.

Nguồn: ProcedureCatalog Application `Drafts/ProcedureDraftService.cs`, `DraftPayloadRequirements.cs`;
AIOCR API `Controllers/ProcedureExtractionsController.cs`, Infrastructure `Extraction/`.

## 5. Application Workflow — Hồ sơ công dân

### WF-01 — Tạo hồ sơ và chụp checklist

- Lấy người nộp từ danh tính đã xác thực; ProcedureId phải hợp lệ và thủ tục đang hoạt động.
- WardCode bắt buộc, tối đa 50, phải có trong IAM; không tự nhận phường bất kỳ.
- CaseCode tối đa 100. Nếu nhiều case phải chọn case hợp lệ; một case có thể tự chọn.
- FormData phải JSON object, tối đa 65.536 byte UTF-8.
- Chọn checklist dùng chung cộng checklist đúng case; sao chép metadata vào hồ sơ:
  mã, tên, thứ tự, bắt buộc, case, số lượng, nộp/xuất trình, loại bản sao, điều kiện, template.
- **WF-CASE-01 (26/11/2026) — Giấy tờ chung + giấy tờ theo trường hợp.** Một thủ tục được vừa có giấy tờ chung vừa có giấy
  tờ riêng từng trường hợp (ví dụ 5 giấy tờ bắt buộc cho mọi người; trường hợp A thêm 2, trường hợp B thêm 3). Giấy tờ/biểu
  mẫu **không gắn `caseCode` là giấy tờ chung**, áp dụng cho mọi trường hợp; giấy tờ gắn `caseCode` chỉ thuộc trường hợp đó.
  Hồ sơ chọn trường hợp A nhận 5 + 2 giấy tờ, không có giấy tờ của B, nên khi nộp chỉ bị kiểm các giấy tờ này. Có từ 2 trường
  hợp mà không chọn, hoặc mã sai (phân biệt hoa thường) → 400 `application.invalid_case`; 1 trường hợp thì tự chọn. Hành vi này
  đã có từ trước, nay có test đơn vị. AI bóc tách: giấy tờ trước tiêu đề "Trường hợp N" đầu tiên hoặc dưới tiêu đề kiểu "Giấy
  tờ chung" để `caseCode` null; dòng giấy tờ tự mang điều kiện ("(i) Trường hợp…", "Đối với trường hợp…", "Nếu…") để không bắt
  buộc kèm `conditionNote`, không tự tạo trường hợp; đoạn chỉ là quy định/trách nhiệm đưa vào `requirements`. Cảnh báo bóc
  tách: giấy tờ chưa gắn trường hợp khi nguồn chia trường hợp → "sẽ là giấy tờ chung, mọi trường hợp đều phải nộp", kèm tên
  (trước đây yêu cầu gắn `caseCode` cho mọi dòng); dòng có điều kiện đang là giấy tờ chung bắt buộc → cảnh báo tách trường hợp
  hoặc đặt không bắt buộc. Giới hạn: chưa đổi được trường hợp sau khi đã tạo hồ sơ (phải hủy và tạo lại); Catalog không cảnh
  báo khi thủ tục có nhiều trường hợp mà không giấy tờ nào gắn mã; chưa chạy thử AI thật. Nguồn: Workflow
  `WorkflowRequests.cs` (CreateApplicationCommand); AIOCR `ProcedureAiContract.CheckCaseCoverage/CheckConditionalItems`,
  `AzureProcedureDocumentExtractor`; test `Workflow/CreateApplicationTests`, `Aiocr/ProcedureCaseExtractionTests`.
- Dữ liệu checklist/form nguồn thiếu hoặc không hợp lệ bị từ chối; không tạo hồ sơ
  với các yêu cầu giấy tờ trùng mã/không thể xác định.
- Mã hồ sơ duy nhất; trạng thái đầu DRAFT. Thủ tục đổi về sau không tự sửa yêu cầu hồ sơ cũ.
- **WF-01a (10/11/2026, BE-H).** Tên giấy tờ/biểu mẫu từ Catalog tối đa 10.000 ký tự (trước đây 255, lỗi 502
  `application.invalid_schema`); cột `application_checklists.title` và `application_comments.field_label` chuyển `text`,
  nhãn nhận xét tối đa 10.000; `applications.procedure_title` 1.000. Chấp nhận `documentCopyType = OTHER`; khi đối chiếu
  giấy tờ minh chứng, `OTHER` như null (không ràng buộc loại bản). Chụp thêm `quantityText`, `note` (lưu `item_note`) và
  mẫu đơn gắn kèm (`form_links` jsonb) vào snapshot checklist. Biểu mẫu được giấy tờ tham chiếu qua `formCodes` gắn vào
  giấy tờ đó (không tạo dòng mới); bắt buộc/số lượng vẫn theo giấy tờ; `formTemplateId` của dòng = mẫu đầu tiên có
  template. Biểu mẫu không được tham chiếu giữ cách cũ (trùng mã → gắn, không trùng → dòng mới) và cũng xuất hiện trong
  `forms[]` của dòng. Dòng có nhiều mẫu: nộp đơn DOCX theo **một trong các** mẫu là đủ (DocumentContentsClient,
  `ChecklistDto.AcceptedTemplateIds`). DTO checklist thêm `quantityText`, `itemNote`, `forms[]` (`formCode`, `formName`,
  `formTemplateId`, `isMandatory`). Hồ sơ tạo trước bản này không có `forms` (null). Migration `ProcedureFlexibleContent`,
  SQL `docs/sql/workflow-procedure-flexible-content.sql`. Nguồn: `WorkflowRequests.cs`, `WorkflowContracts.cs`,
  `DocumentContentsClient.cs`, `ReviewValidation.cs`, `WorkflowDbContext.cs`.

### WF-02 — Cập nhật và kiểm tra giấy tờ

- API sửa checklist trực tiếp áp dụng hồ sơ DRAFT của chính người dùng, đúng checklist ID.
- Trạng thái checklist cho phép PENDING, COMPLETED, REJECTED ở validator cập nhật.
- FileUrl tối đa 500, nếu có phải HTTPS tuyệt đối, không chứa thông tin đăng nhập;
  Note tối đa 4.000. FileUrl chỉ metadata, không chứng minh file tồn tại.
- Khi đánh dấu hoàn tất/nộp/nộp lại, API kiểm tra nội dung từ DocumentForm.
- Item gắn FormTemplateId cần form đúng hồ sơ/checklist/template, ở trạng thái
  Submitted/ReadyForDownload và file thực sự tồn tại. Một form điện tử có thể in nhiều bản;
  không yêu cầu tạo nhiều submission chỉ để đủ số bản giấy.
- Item giấy tờ cần supporting documents đúng checklist, file tồn tại, số lượng dương,
  đúng loại bản sao/hình thức nếu checklist quy định; cộng số lượng phải đủ yêu cầu.
- Không dùng form khác template hoặc chỉ client đánh dấu COMPLETED để thay tài liệu.
- Thiếu checklist bắt buộc: 422 `application.checklist_incomplete`.
  Thiếu bằng chứng file: 422 `application.documents_incomplete`.
  DocumentForm không xác minh được: lỗi phụ thuộc, không cho qua mặc định.

### WF-03 — Vòng đời

| Chuyển trạng thái | Điều kiện chính |
| --- | --- |
| DRAFT → SUBMITTED | Chính chủ; đủ checklist và tài liệu; tạo snapshot nộp |
| SUBMITTED → UNDER_REVIEW | Front Desk đúng phường, không phải chủ hồ sơ; chưa bị cán bộ khác nhận |
| UNDER_REVIEW → NEED_REVISION | Đúng cán bộ thụ lý; có nhận xét OPEN ở version hiện tại |
| NEED_REVISION → SUBMITTED | Chính chủ nộp lại; đúng expected version; đủ dữ liệu/tài liệu |
| UNDER_REVIEW → DOCUMENTS_READY | Đúng cán bộ/phường; có snapshot; không còn OPEN; checklist bắt buộc COMPLETED; kiểm tra tài liệu qua DocumentForm |
| APPROVED/REJECTED cũ | Chỉ giữ dữ liệu lịch sử; không có endpoint chuyển mới, không tự suy ra giấy tờ sẵn sàng |

- DOCUMENTS_READY ghi DocumentsReadyAt UTC, lịch sử và Outbox cùng transaction; không cho sửa/bắt lỗi tiếp. Endpoint confirm-readiness không có body, chỉ FD được phân công đúng phường, không tự xác nhận hồ sơ. API xác nhận lần hai trả 409.
- Reason từ chối/yêu cầu sửa chịu validator tương ứng, tối đa 4.000 ký tự.
- DRAFT/NEED_REVISION → CANCELLED: chủ hồ sơ gọi POST /api/v1/applications/{id}/cancel với workflow.cancel; các trạng thái khác trả409. Hủy không xóa hồ sơ.
- Không gửi trực tiếp chuỗi Status để tùy ý nhảy qua vòng đời.

### WF-04 — Phường, người thụ lý, comments và version

- FD hoặc Manager có workflow.read được xem chi tiết cùng phường, trừ hồ sơ tự nộp; không yêu cầu AssignedOfficerId cho quyền đọc. Thiếu phường bị chặn. Quyền đọc không cấp quyền thao tác.
- Manager chỉ đọc (kể cả tài khoản có đồng thời role FD); assign/comment/request-revision/confirm-readiness yêu cầu FD không có role Manager và permission tương ứng. Sau assign, thao tác còn kiểm tra đúng người thụ lý. Không tự thẩm định hồ sơ mình nộp.
- Danh sách tổng hợp loại hồ sơ tự nộp, cùng phường; pending Manager thấy tất cả SUBMITTED/UNDER_REVIEW trong phường, FD giữ bộ lọc chưa phân công/được giao cho mình. Cả hai trả assignedOfficerId nullable.
- Role Admin/Manager không tự động bỏ qua điều kiện cán bộ thụ lý.
- Comment chỉ khi UNDER_REVIEW, đúng version hiện tại; target FORM_FIELD hoặc CHECKLIST_ITEM
  phải thực sự có trong snapshot. Version cũ trả 409.
- Comment target ID tối đa 100, label 255, nội dung 4.000; version > 0.
- Nộp lại phải gửi đủ chính xác bộ checklist ID của hồ sơ, không tự thêm/bỏ item;
  trạng thái trong payload nộp lại là PENDING/COMPLETED, ID không trùng.
- Payload nộp lại được validate trước khi duyệt mảng hoặc gọi DocumentForm:
  phần tử null/ID trùng/kiểu dữ liệu không hợp lệ trả lỗi validation thay vì lỗi 500.
- Nộp lại tạo version mới và xử lý nhận xét cũ; diff đọc các version của đúng hồ sơ,
  không trộn version của hồ sơ khác.
- Snapshot dữ liệu JSON không đồng nghĩa đã đóng băng tất cả blob/file nhị phân lịch sử.
- Danh sách hồ sơ: page 1..1.000.000, pageSize 1..100; bộ lọc queue kiểm tra trạng thái/ngày.

Nguồn: Workflow Application `WorkflowValidation.cs`, `WorkflowRequests.cs`,
`ReviewValidation.cs`, `ReviewHandlers.cs`, `DocumentReadinessRequests.cs`;
API `DocumentContentsClient.cs`; Infrastructure `ApplicationReviewStore.cs`.

## 6. DocumentForm — Mẫu, dữ liệu đã điền, tài liệu và PDF

### DOC-01 — DOCX upload

- Chấp nhận `.docx` và `.doc`, không rỗng, tối đa 20 MiB; kiểm tra cả độ dài thực đọc.
- **`.docx`**: Gói DOCX tối đa 5.000 entry, tổng dung lượng giải nén tối đa 100 MiB. Phải mở được bằng OpenXML, đúng loại Document, có document body, không VBA project. Đổi đuôi file khác thành `.docx` không đủ để được chấp nhận.
- **`.doc`**: Phải có OLE2 header (`D0 CF 11 E0 A1 B1 1A E1`), ít nhất 512 byte, chứa stream `WordDocument`, và không chứa stream `_VBA_PROJECT` (macro). File text/binary khác đổi đuôi thành `.doc` sẽ bị từ chối.
- MIME type trả về: `.docx` → `application/vnd.openxmlformats-officedocument.wordprocessingml.document`; `.doc` → `application/msword`.
- File mẫu và file người dân đã điền là hai loại dữ liệu riêng; sửa file người dân không được ghi đè mẫu dùng chung.
- Nguồn: `DocxUpload.cs`, `UploadFormTemplateDocxCommand.cs`, `DownloadFormTemplateDocxQuery.cs`.

### DOC-02 — Schema E-Form

- Schema phải JSON hợp lệ, có title, ít nhất một section và ít nhất một field.
- Section có ID/title, ID không trùng; Field có ID/label, ID chỉ chữ/số/`_`,
  không trùng toàn form (kiểm tra trùng không phân biệt hoa/thường).
- Field type phải được hỗ trợ; options không null/không chứa phần tử null.
- Select/Radio có ít nhất một option; label/value không rỗng, value không trùng.
- Min/max độ dài không âm và đúng thứ tự; min/max giá trị đúng thứ tự;
  RegexPattern phải biên dịch được. Kiểm tra regex dữ liệu có timeout 100 ms.
- Dữ liệu điền phải JSON object, không có field lạ/trùng; field value là scalar,
  không object/array. Tên field dữ liệu phải khớp schema.
- Một giá trị tối đa 10.000 ký tự; không ký tự điều khiển ngoài xuống dòng CR/LF.
- Checkbox dùng JSON boolean. Date dùng `yyyy-MM-dd`; DateTime phải parse được;
  Number/Currency phải là số hợp lệ và thỏa min/max nếu cấu hình.
- Email theo định dạng email; PhoneNumber theo mẫu Việt Nam 0/+84 và chín số tiếp theo;
  NationalId chấp nhận 9 hoặc 12 chữ số. Đây là kiểm tra định dạng, không xác minh danh tính.
- Select/Radio phải nằm trong options; required/min/max/regex theo schema.
  Lưu nháp có thể dùng kiểm tra chưa yêu cầu đủ field, submit phải kiểm tra đầy đủ.

### DOC-03 — Liên kết và quyền sửa

- Submission/supporting document phải gắn đúng ApplicationId và ChecklistId.
  Không liên kết checklist của hồ sơ khác; template phải khớp item nếu item yêu cầu template.
- Citizen chỉ quản lý tài liệu của mình, sửa khi Workflow DRAFT hoặc NEED_REVISION.
- API đọc giấy tờ/PDF dùng chung kiểm tra chính chủ trước, sau đó mới kiểm tra cán bộ
  được phân công nếu không tìm thấy hồ sơ chính chủ. Tài khoản đồng thời là công dân
  và Front Desk vẫn xem được tài liệu của mình. API thẩm định vẫn cấm tự thẩm định.
- Officer chỉ truy cập hồ sơ được giao, đúng phường qua Workflow; sửa/annotate chỉ UNDER_REVIEW.
- Hồ sơ DOCUMENTS_READY và hồ sơ APPROVED/REJECTED lịch sử không tiếp tục sửa qua các API bảo vệ này.
- Submission cũ thiếu liên kết hồ sơ/checklist không mặc nhiên được cán bộ duyệt;
  phải xử lý liên kết đúng, không dùng đường cũ để bỏ kiểm tra phạm vi.
- Supporting upload/delete dành cho citizen; cán bộ được đọc khi đúng phạm vi.
- Một cặp application/checklist chỉ có một user submission hoạt động theo unique index lọc.
- Cập nhật submission có sẵn không được đổi liên kết sang application/checklist khác.
  Đã có đơn cho checklist thì sửa đơn đó, không POST tạo đơn trùng.
- Lưu nháp cần template tồn tại, đang hoạt động và đã có DOCX mẫu;
  template bị tắt không được dùng để lưu nháp theo luồng này.
- Blob mất hoặc không đọc được phải báo lỗi; bản ghi database có đường dẫn không đủ
  để chứng minh tài liệu đáp ứng yêu cầu hồ sơ.
- Phản hồi DocumentForm có phần tử null, ID rỗng hoặc ID lặp trong cùng danh sách
  không được dùng cộng số lượng: Workflow trả 503 `application.documents_unavailable`.
- **DOC-03a (10/11/2026, BE-H).** Dòng checklist có mẫu (`formTemplateId` hoặc `forms[].formTemplateId` từ Workflow) chỉ
  nhận đơn DOCX theo một trong các mẫu đó; tải giấy tờ minh chứng hoặc đơn mẫu khác → 400 `document.template_mismatch`.
  Workflow bản cũ không trả `forms` thì chỉ dùng `formTemplateId` như trước. Nguồn: DocumentForm `API/Security/ApplicationAccess.cs`.

### DOC-04 — Giấy tờ minh chứng

- File không rỗng, tối đa 20 MiB; loại cho phép theo extension gồm PDF, JPG, JPEG,
  PNG, DOC, DOCX. Không coi extension là chứng nhận nội dung đã an toàn/xác thực.
- Quantity > 0. SubmissionType nếu có là NOP/XUAT_TRINH;
  DocumentCopyType nếu có là ORIGINAL/CERTIFIED_COPY/REGULAR_COPY.
- Khai “bản sao chứng thực” chỉ là metadata; hệ thống không tự chứng thực pháp lý file.

### DOC-05 — Xác nhận giấy tờ sẵn sàng và kết xuất PDF

- Workflow sở hữu trạng thái. DocumentForm confirm-readiness/request-revision chuyển yêu cầu sang Workflow, không xác nhận form độc lập để vượt điều kiện của Application.
- Workflow DOCUMENTS_READY hoặc OFFICIALLY_RECEIVED cho phép xuất/list/download PDF và đọc QR. Thiếu điều kiện trả 409 document.application_not_ready; không nới quyền cho cán bộ.
- DocumentForm đồng bộ submission Submitted sang ReadyForDownload khi xác minh truy cập. Đây là đồng bộ khi đọc, có thể thử lại, không phải transaction xuyên service. Form Draft/RevisionRequested không tự được xác nhận.
- PDF dùng submission đã lưu, đúng application, chưa xóa, ReadyForDownload; không nhận file thay thế. Form chưa sẵn sàng trả document.submission_not_ready.
- QR chỉ là tham chiếu giấy tờ chuẩn bị. Giữ tên bảng document.approved_qrs và routes approved-qr để tương thích. Từ 09/11/2026 (DOC-QR-05) QR được tạo ngay lần đầu DocumentForm xác minh hồ sơ đang DOCUMENTS_READY/OFFICIALLY_RECEIVED (mọi API đọc dùng `requireReady`, kể cả GET approved-qr), không đợi kết xuất PDF; kết xuất PDF vẫn tạo nếu còn thiếu. Hồ sơ không có đơn DOCX vẫn có QR với `submission_id = NULL`. unique application_id giữ nguyên; request song song tạo trùng thì bỏ bản sau. Không phải ký số/con dấu/quyết định hành chính.
- Gotenberg hoạt động và kết quả phải có header %PDF-. Chỉ bỏ comment trên bản sao để kết xuất, không sửa DOCX gốc. Mỗi lần xuất tạo file/bản ghi mới.
- Nhận xét trong Word không tự sinh comment OPEN Workflow. Yêu cầu bổ sung phải có nhận xét hợp lệ trong Workflow.
- Kiểm tra file tồn tại/metadata qua HTTP trước xác nhận; trạng thái, snapshot, comment, checklist được kiểm tra lại dưới khóa hàng khi chuyển trạng thái. Chưa có khóa giao dịch phân tán chống request sửa file đang chạy hoặc xóa Blob ngoài hệ thống đồng thời.

### DOC-TPL-PUB-01 — Tải phôi mẫu công khai (BE-J, 10/11/2026)

- `GET /api/v1/public/form-templates/{templateId}/download-docx` không cần đăng nhập. Chỉ phục vụ mẫu chưa xóa,
  `IsActive = true`, có `FileDocxUrl` và blob còn tồn tại; mọi trường hợp khác trả cùng 404 `document.template_not_found`.
  API có token (`/api/v1/form-templates/{id}/download-docx`) giữ nguyên hành vi cũ (tải được cả mẫu đang ẩn cho quản trị).
- Giới hạn `PublicForms:MaxRequestsPerMinutePerIp` (mặc định 60, 5–1000)/phút/IP → 429 `document.rate_limited`,
  `Retry-After: 60`. Đếm riêng với giới hạn QR (`public-qr`). IP lấy như IAM-01a (`CallerIp`).
- Tên file trả về theo tên mẫu (bỏ ký tự không hợp lệ, tối đa 150 ký tự, đuôi `.docx`).
- **Giới hạn:** không kiểm mẫu có thuộc thủ tục đang công khai hay không (DocumentForm không giữ dữ liệu Catalog) — phôi
  trống không có dữ liệu cá nhân, chủ dự án chấp nhận. Bộ đếm trong bộ nhớ từng replica.
- **Nguồn:** `PublicFormTemplatesController.cs`, `DownloadFormTemplateDocxQuery.cs` (`PublicOnly`), DocumentForm `Program.cs`.

### DOC-06 — Mẫu dùng chung và giới hạn lưu trữ

- Template code/title không rỗng; code trim và chuyển chữ hoa, không trùng.
  Database giới hạn code 50, title 255 ký tự.
- Các version mẫu có cặp TemplateId/VersionNumber duy nhất; submission tham chiếu
  version mẫu có khóa ngoại hạn chế xóa, tránh xóa mất mẫu đang được tham chiếu.
- UserSubmission dùng UpdatedAtUtc làm concurrency token: không xem cập nhật đồng thời
  là được phép ghi đè bản mới của người khác.
- Database UserSubmission: BlobUrl tối đa 2.048, FileName 512, Status 50,
  OfficerComment 2.000 ký tự. Không nhầm giới hạn comment này với comment Workflow 4.000.
- SupportingDocument: FileName tối đa 255, ContentType 100;
  SubmissionType/DocumentCopyType tối đa 30 ký tự ở database.
- Các giới hạn database không tự bảo đảm mọi vi phạm đều đã được controller chuyển
  thành lỗi 400 thân thiện; FE vẫn cần tuân theo dữ liệu API/schema hợp lệ.

Nguồn: DocumentForm Application `Services/`, `Commands/`, Domain `Entities/`;
API `Security/ApplicationAccess.cs`, `Security/DocumentAuthentication.cs`, `Controllers/`;
Infrastructure `Pdf/GotenbergPdfRenderEngine.cs`.

## 7. Notifications — Thông báo và SignalR

### NOTI-01 — Dữ liệu và người nhận

- RecipientUserId không rỗng; ApplicationId có thể null nhưng không Guid.Empty.
- Title không rỗng, tối đa 255; Content không rỗng.
- Type: APPLICATION_STATUS_CHANGED, INLINE_COMMENT_ADDED, ASSIGNED_OFFICER, SYSTEM_ALERT.
- **NOTIFY-COMMENT-01 (10/11/2026):** sự kiện COMMENT (cán bộ thêm nhận xét khi hồ sơ UNDER_REVIEW) không còn tạo thông báo
  cho ai (kể cả email). Lý do: nhận xét là phát hiện nội bộ, có thể bị rút và người dân không thấy nhận xét đã rút; người dân
  được báo một lần qua STATUS `NEED_REVISION` ("Hồ sơ yêu cầu bổ sung"). Type `INLINE_COMMENT_ADDED` chỉ còn ở thông báo cũ.
  Workflow vẫn phát sự kiện COMMENT; Analytics bỏ qua. Nguồn: `NotificationInboxWorker.StatusRecipient`.
- **NOTIFY-RESUBMIT-01 (10/11/2026):** Workflow gắn `resubmitted = true` vào sự kiện STATUS SUBMITTED sinh từ NEED_REVISION
  (trường tuỳ chọn mới của `WorkflowEvent`, sự kiện cũ = null). Nếu hồ sơ nộp lại **không còn cán bộ** (đã gỡ theo
  WF-ASSIGN-REL-01), ngoài cán bộ một cửa của phường, Analytics báo thêm Manager của phường (vai trò MANAGER + quyền
  `workflow.staffing.manage`) với tiêu đề "Hồ sơ nộp lại chưa có cán bộ thụ lý", in-app và email nếu bật. Thông báo này không
  gắn mã phường để bước gửi không chặn Manager. Nộp lần đầu hoặc nộp lại khi cán bộ cũ còn giữ: không báo Manager.
  Nguồn: `WorkflowOutboxCapture.Capture`, `NotificationInboxWorker.ResubmittedToPool`/`StatusRecipient`/`Create`.
- **NOTIFY-TEXT-01 (25/11/2026):** nội dung thông báo in-app nói rõ việc đã xảy ra theo trạng thái và người nhận
  (gửi, gửi lại, đang kiểm tra, cần bổ sung, giấy tờ sẵn sàng kèm "mang bản giấy và mã QR", tiếp nhận tại quầy, hủy; với cán
  bộ: hồ sơ mới chờ tiếp nhận, công dân đã gửi lại, được giao, trả về hàng đợi, chuyển cán bộ khác) thay cho câu chung "có cập
  nhật". Nộp lại (`resubmitted = true`) có tiêu đề riêng: cán bộ "Công dân đã gửi lại hồ sơ", công dân "Hồ sơ đã được gửi
  lại". Không đưa lý do nội bộ hay nội dung nhận xét vào thông báo. Người nhận, loại và đường dẫn không đổi. Chỉ áp dụng cho
  thông báo tạo sau khi deploy Analytics. Nguồn: `NotificationInboxWorker.Create`/`Body`.
- **NOTIFY-READALL-01 (12/11/2026):** hub `MarkAllRead(before?)` đánh dấu đã đọc trong **một** lệnh cập nhật mọi thông báo
  thỏa đúng bộ lọc của `GetUnreadCount`: của chính người gọi, kênh IN_APP, chưa đọc, không gắn phường hoặc gắn đúng phường
  hiện tại của kết nối (thông báo của phường cũ/khác giữ nguyên). `before` (UTC, tùy chọn) chỉ đánh dấu thông báo có
  `CreatedAt <= before`; thời gian không có múi giờ được coi là UTC. Trả số vừa đánh dấu; không có gì thì trả 0, không báo lỗi,
  không phát realtime. Có thay đổi thì phát `pg_notify` một lần (replica khác tính lại bộ đếm cho kết nối của người dùng) và đẩy
  `UpdateUnreadCount` tới các kết nối hợp lệ trên replica hiện tại. Giới hạn: như `MarkRead`, cùng một kết nối có thể nhận
  `UpdateUnreadCount` hai lần (đẩy trực tiếp + qua listener) với cùng giá trị; FE chỉ cần gán số. Nguồn:
  `NotificationService.MarkAllReadAsync`/`Unread`, `NotificationHub.MarkAllRead`; test `MarkAllReadScopeTests` (chỉ kiểm bộ lọc,
  lệnh cập nhật cần PostgreSQL).
- **Giới hạn phát hiện 10/11/2026 (chưa sửa):** `NotificationDeliveryWorker` đánh dấu Suppressed mọi thông báo có
  `RecipientWardCode` mà người nhận không phải cán bộ một cửa. Thông báo lịch/nghỉ phép gửi Manager đặt mã phường nên phần
  gửi realtime/email bị chặn (bản ghi in-app vẫn còn trong DB). Chủ dự án (10/11/2026): không cần email cho Manager khi có
  đơn nghỉ; giữ nguyên, Manager xem trong danh sách thông báo.
- Channel database: IN_APP, SMS, EMAIL. Có enum/channel không chứng minh SMS/Email thật đã hoạt động.
- ActionUrl nếu có tối đa 500, bắt đầu `/`, không `//`, dấu `\` hoặc ký tự điều khiển;
  không dùng thông báo để chuyển hướng tới website tùy ý.
- Chưa đọc: IsRead=false và ReadAt=null; đã đọc phải có ReadAt.
- Chỉ lấy/đánh dấu thông báo của người nhận hiện tại, kèm phạm vi phường nếu thông báo gắn phường.
- Danh sách page 1..1.000.000, pageSize 1..100. Đánh dấu đã đọc lại không tạo lần đọc mới.

### NOTI-02 — Kết nối và sự kiện

- Hub yêu cầu JWT; user group do server xác định, không cho client tự chọn user khác.
  Nhóm phường theo access context cán bộ, không theo ward tùy ý do FE truyền.
- Có kiểm tra lại quyền/phiên và đóng kết nối hết hạn; thay đổi quyền không được hiểu
  là đã đồng bộ tức thì trên mọi connection ở mọi thời điểm.
- Chu kỳ revalidate mặc định 15 giây, cấu hình được clamp trong 5..300 giây.
  Thay đổi fingerprint user/phường/role/permission hoặc không xác minh được IAM
  khiến connection bị ngắt. Nhóm phường yêu cầu role và permission tương ứng.
- Lưu notification và delivery trước khi worker gửi. Workflow dùng outbox;
  consumer dùng inbox/chống trùng để xử lý sự kiện được giao lại.
- Inbox/delivery retry khi lỗi; đủ 10 lần lỗi chuyển Dead. Kênh chưa cấu hình có thể
  chuyển Blocked với `notification.channel_not_configured`, không được coi là đã gửi.
  Sự kiện sai hợp đồng được chuyển dead-letter; không retry vô hạn như dữ liệu hợp lệ.
- Unique event/người nhận/channel và notification/channel hạn chế tạo trùng dữ liệu.
  Không cam kết trình duyệt chỉ nhận đúng một lần; FE nên deduplicate theo notification ID.
- Mất realtime không làm mất dữ liệu đã lưu: FE tải lại danh sách/số chưa đọc sau reconnect.
- Lỗi cập nhật bộ đếm realtime không hoàn tác trạng thái đã đọc đã lưu trong database.
- Cấu hình hỗ trợ realtime hiện tại: AnalyticsSystem một replica, một revision nhận traffic. Chưa có backplane SignalR; không chạy nhiều replica/revision cùng xử lý delivery nếu cần đảm bảo push tới connection đang mở. Notification đã lưu vẫn đọc lại được sau reconnect.
- Trước khi phát notification/bộ đếm, kiểm tra lại từng connection với IAM và chỉ gửi tới connection hợp lệ trên replica hiện tại; notification gắn phường còn đối chiếu quyền queue/phường. Không cam kết quyền bất biến trong khoảng giữa lần xác minh IAM và gửi.
- Inbox dùng savepoint: lỗi xử lý/lưu notification rollback toàn bộ notification/delivery của lần đó trước khi ghi retry. Đủ 10 lần lỗi chuyển Dead. Nếu chính database không thể ghi retry, transaction rollback và dữ liệu Pending vẫn còn; cần phục hồi DB.
- Delivery Sent chỉ nghĩa worker hoàn tất lệnh gửi SignalR, không chứng minh người dùng online hoặc đã nhận/đọc. FE luôn đồng bộ danh sách và bộ đếm sau reconnect.
- Email/SMS chưa có cấu hình nhà cung cấp được người dùng xác nhận: không coi gửi thật
  đã hoàn tất hoặc tự bật dịch vụ trả phí.

Nguồn: AnalyticsSystem Application `Notifications.cs`, Infrastructure
`NotificationService.cs`, `NotificationHub.cs`, `NotificationConnectionGuard.cs`,
`NotificationDbContext.cs`; EventBus và các worker outbox/inbox/delivery.

## 8. Ràng buộc database không được bỏ qua

### DB-01 — Duy nhất và khóa liên kết

- IAM: Username, Email, IdentityNumber khi có, RoleName, PermissionCode, Token digest,
  Ward.Code là các trường unique. UserRole và RolePermission dùng khóa ghép.
  Profile quan hệ 1–1 bằng UserId.
- Procedure: ProcedureCode unique; ProcedureId/VersionNumber unique; CategoryId phải
  liên kết category. ContentPayload/SnapshotData lưu JSONB; mảng checklist/form cũng JSONB.
- Workflow: ApplicationCode unique, ApplicationId/VersionNumber unique,
  ApplicationId/Checklist.Code unique. VersionNumber > 0.
- Workflow status gồm DRAFT, SUBMITTED, UNDER_REVIEW, NEED_REVISION, DOCUMENTS_READY; DB còn giữ APPROVED, CANCELLED,
  REJECTED. Checklist status chỉ PENDING, COMPLETED, REJECTED.
- Comment status OPEN/RESOLVED; target type FORM_FIELD/CHECKLIST_ITEM; liên kết version
  phải đúng hồ sơ theo cấu hình khóa của database.
- DocumentForm: template code unique; template/version unique; application/checklist
  submission unique theo điều kiện index (không áp dụng như unique vô điều kiện cho mọi dòng đã xóa).
- Notifications: các unique/check đã nêu ở NOTI; index người nhận/trạng thái phục vụ truy vấn.
- JSONB hợp lệ cú pháp không đồng nghĩa hợp lệ nghiệp vụ: các điều kiện case, số lượng,
  template và quyền vẫn phải qua Application/API.
- Kiểm tra “chưa tồn tại” ở Application không thay thế unique index khi hai request chạy đồng thời.

Nguồn: các `Infrastructure/Persistence/Configurations/`, `WorkflowDbContext.cs`,
`NotificationDbContext.cs` và migrations tương ứng. Giới hạn chuỗi API nêu ở từng nhóm
có thể hẹp hơn kiểu `text` của database; không bỏ validator vì cột vẫn lưu được.

## 9. Các giới hạn phải hiểu đúng

- Tài liệu mô tả quy tắc đã thấy trong source, không xác nhận migration/config/image
  của Azure đã đồng bộ. Local chạy được không chứng minh deploy có cùng cấu hình.
- Không bảo đảm AI luôn trả đủ trường hoặc luôn đúng; có luồng đối soát thủ công.
  Chưa coi cơ chế tách tài liệu theo nghiệp vụ/ghép liên kết tự động là đã hoàn thiện.
- Không có transaction phân tán khóa toàn bộ Workflow + DocumentForm + Blob.
  Kiểm tra trạng thái trước ghi vẫn có khả năng race với request đang chạy ở service khác.
- Kiểm tra định dạng CCCD/điện thoại hoặc metadata bản sao không xác minh dữ liệu với cơ quan nhà nước.
- JSON Schema của AI không thay thế validator xuất bản; JSONB của DB không thay thế cả hai.
- Một số thông báo lỗi DocumentForm vẫn bằng tiếng Anh. Không khẳng định toàn bộ lỗi
  trong source đã Việt hóa chỉ vì tài liệu này viết tiếng Việt.
- Chủ dự án đã bỏ test projects. Build sạch chỉ chứng minh biên dịch; không phải bằng
  chứng mọi ràng buộc đã có unit/integration test hay đã qua kiểm thử deploy.
- Khi thêm tính năng mới, phải đối chiếu lại nguồn bên dưới từng nhóm và cập nhật chính file này.

## 10. Danh mục permission nghiệp vụ dùng chung

Các mã dưới đây lấy từ `WardMate.SharedKernel/Web/FeaturePermissions.cs`.
Chúng không thay thế kiểm tra phạm vi bản ghi và không phải danh sách mọi policy
riêng của từng service. Quyền thực tế còn phụ thuộc dữ liệu gán role trong IAM.

**Procedure:**

- Đọc/tạo/sửa/xuất bản: `procedure.read`, `procedure.create`, `procedure.update`, `procedure.publish`.
- Trạng thái/lịch sử/nguồn: `procedure.status`, `procedure.versions.read`,
  `procedure.rollback`, `procedure.source.read`.
- Danh mục: `procedure.categories.manage`.
- Bản nháp: `procedure.drafts.read`, `procedure.drafts.upload`, `procedure.drafts.update`,
  `procedure.drafts.extract`, `procedure.drafts.publish`, `procedure.drafts.delete`.

**Workflow:**

- Người nộp: `workflow.create`, `workflow.read`, `workflow.checklist.write`,
  `workflow.submit`, `workflow.resubmit`.
- Cán bộ: `workflow.queue.read`, `workflow.assign`, `workflow.comments.write`,
  `workflow.revision.request`, `workflow.readiness.confirm`.
- Đối soát: `workflow.comments.read`, `workflow.versions.read`, `workflow.diff.read`.

**IAM trong danh mục dùng chung:**

- `iam.accounts.read`, `iam.accounts.manage`, `iam.wards.read`, `iam.wards.manage`,
  `iam.rbac.manage`, `iam.audit.read`.
- IAM còn có các quyền riêng như `iam.manage`, `iam.profile.read`, `iam.profile.write`.
  Không dùng tổng số ở danh mục dùng chung để kết luận số permission trong database deploy.

## 11. Điểm bắt đầu đối chiếu mã nguồn

Đường dẫn tương đối dưới đây dùng được khi mở repository trong IDE hoặc GitHub:

- [Validator đăng ký/đăng nhập](../src/Services/WardMate.Services.IAM/WardMate.Services.IAM.Application/Validation/AuthValidators.cs).
- [Phạm vi quản lý tài khoản](../src/Services/WardMate.Services.IAM/WardMate.Services.IAM.Infrastructure/Persistence/ManagementScope.cs).
- [Validator thủ tục](../src/Services/WardMate.Services.ProcedureCatalog/WardMate.Services.ProcedureCatalog.Application/Management/ProcedureInputValidator.cs).
- [Luồng bản nháp](../src/Services/WardMate.Services.ProcedureCatalog/WardMate.Services.ProcedureCatalog.Application/Drafts/ProcedureDraftService.cs).
- [Đọc PDF và fallback thủ công](../src/Services/WardMate.Services.AIOCR/WardMate.Services.AIOCR.Infrastructure/Extraction/TextFirstProcedureExtractor.cs).
- [Thẩm định/nộp lại hồ sơ](../src/Services/WardMate.Services.ApplicationWorkflow/WardMate.Services.ApplicationWorkflow.Application/ReviewHandlers.cs).
- [Kiểm tra bằng chứng file trước nộp](../src/Services/WardMate.Services.ApplicationWorkflow/WardMate.Services.ApplicationWorkflow.API/DocumentContentsClient.cs).
- [Phạm vi tài liệu theo hồ sơ](../src/Services/WardMate.Services.DocumentForm/WardMate.Services.DocumentForm.API/Security/ApplicationAccess.cs).
- [Tra cứu QR công khai](../src/Services/WardMate.Services.DocumentForm/WardMate.Services.DocumentForm.Application/Queries/QrLookupQuery.cs).
- [Danh sách hồ sơ cán bộ](../src/Services/WardMate.Services.ApplicationWorkflow/WardMate.Services.ApplicationWorkflow.Application/ReviewContracts.cs).
- [Schema và dữ liệu biểu mẫu](../src/Services/WardMate.Services.DocumentForm/WardMate.Services.DocumentForm.Application/Services/FormSchemaEngine.cs).
- [Thông báo của người nhận](../src/Services/WardMate.Services.AnalyticsSystem/WardMate.Services.AnalyticsSystem.Infrastructure/NotificationService.cs).

## Nhật ký tài liệu

- 01/11/2026 — AI-OFFICER-ASSIST-01: trợ lý AI kiểm tra cả bộ hồ sơ (DOCX + giấy tờ) cho cán bộ đang thụ lý; Gemini 429 → 429 ai.provider_busy kèm Retry-After; thử lại 1 lần khi Gemini lỗi 5xx.

- 30/10/2026 — AI-GUEST-01: chatbot không cần đăng nhập, hạn mức riêng cho khách theo IP; gateway chuyển IP thật.

- 30/10/2026 — AI-USAGE-01, HEALTH-01: hạn mức/nhật ký lượt gọi Gemini; /health/ready kiểm tra DB và RabbitMQ.

- 30/10/2026 — ACCESS-CACHE-01: cache 200 của IAM access-context tối đa 30 giây (cấu hình 0–60), thay quy tắc không cache trong IAM-SEC-02 và WORKFLOW-FE-1026.

- 20/10/2026 — QR-BACKWARD-COMPAT-001: Bổ sung cơ chế tương thích ngược cho mã QR đã cấp trước đây: (1) Endpoint `GET /api/v1/applications/{id}` cho phép truy cập nặc danh (`[AllowAnonymous]`), nếu không có Bearer token sẽ tự động HTTP 302 Redirect về `GET /api/v1/public/qr-lookup?applicationId={id}`, đảm bảo người dân quét lại mã QR cũ trên PDF in trước đây vẫn xem được thông tin công khai hợp lệ mà không bị lỗi 401/403. (2) `GeneratePdfDocumentCommand` tự động cập nhật bản ghi `ApprovedQr` cũ sang URL tra cứu công khai mới và sinh lại hình ảnh QR khi xuất PDF mới.

- 19/10/2026 — OFFICER-QR-001: bổ sung endpoint danh sách tổng hợp hồ sơ phường `GET /api/v1/officer/applications` (ràng buộc: chỉ xem hồ sơ cùng `ward_code`, không xem hồ sơ do chính cán bộ nộp, hỗ trợ lọc nhiều trạng thái phân tách bằng dấu phẩy, phân trang tối đa 100). Thêm endpoint tra cứu QR công khai không cần auth `GET /api/v1/public/qr-lookup` hỗ trợ phân giải URL/GUID/token trả thông tin hợp lệ của tờ khai đã duyệt. Cấu hình Gotenberg URL trên Azure Container Apps yêu cầu HTTPS.

- 15/10/2026 — QR-PDF-001 (TASK-22, TASK-23): thêm ràng buộc mã QR tra cứu hồ sơ đã phê duyệt
  (bảng `document.approved_qrs`, unique index `application_id`), đóng dấu QR OpenXML 3.5cm x 3.5cm
  vào cuối văn bản DOCX trước khi render Gotenberg PDF; bảo vệ quyền truy cập API tải QR theo trạng thái APPROVED.

- 15/10/2026 — FLOW-REVIEW-001: thống nhất kiểm tra checklist/case/form trước xuất bản;
  validate resubmit trước gọi phụ thuộc; chặn phản hồi bằng chứng null/trùng;
  sửa quyền đọc tài liệu cho tài khoản có đồng thời role công dân và Front Desk.

- 14/10/2026 — DOC-CONSTRAINTS-001: tạo sổ tay theo source hiện hành; bao gồm IAM,
  Procedure/Drafts/AIOCR, Workflow/checklist, DocumentForm/PDF, Notifications,
  ràng buộc database, CSRF/CORS/token và các giới hạn liên service.


### 17/10/2026 — WF-READINESS-001

- Cập nhật luật vòng đời và DOC-05, bỏ API approve/reject; giữ dữ liệu cũ không tự chuyển. Application DTO dùng documentsReadyAt. Checklist REJECTED là trạng thái mục giấy tờ, không phải từ chối giải quyết Application.
- Bắt buộc apply migration Workflow DocumentReadiness và IAM WorkflowReadinessPermission trước khi chạy code mới. Giữ Database:AutoMigrate=false ở production nếu dùng job migration riêng. Không chạy Down tự động: IAM không tự cấp lại quyền cũ; Workflow chặn Down khi đã có DOCUMENTS_READY.
- Grant mới kế thừa các role đang có workflow.approve; gỡ hai permission cũ. Workflow lấy quyền mới qua access-context IAM mỗi request; FE nên refresh/login để đồng bộ menu và claims.
- Nguồn: ApplicationWorkflow.Application/DocumentReadinessRequests.cs, API/Controllers/ApplicationReviewController.cs, Infrastructure/WorkflowDbContext.cs; DocumentForm.API/Security/ApplicationAccess.cs; SharedKernel/Web/FeaturePermissions.cs; migration IAM WorkflowReadinessPermission.

- Triển khai đồng bộ IAM/Workflow/DocumentForm/AnalyticsSystem, tạm dừng thao tác review trong lúc chuyển phiên bản: migration IAM gỡ quyền cũ nên API cũ sẽ không còn đủ quyền. Kiểm tra luồng Docker trước Azure; chưa xác nhận runtime toàn luồng trong phiên này.

### 17/10/2026 — TASK-25/27: kiểm tra độ tin cậy thông báo

- Cập nhật NOTI-02: rollback Inbox trước khi ghi retry, log định danh sự kiện/delivery và số lần lỗi; kiểm tra từng connection trước khi gửi notification/bộ đếm. Không log token hoặc payload.
- Phân biệt Sent với xác nhận client; giới hạn một replica/revision do chưa có backplane. SMS/Email giữ hoãn. Nguồn: NotificationInboxWorker.cs, NotificationDeliveryWorker.cs, NotificationConnectionGuard.cs, NotificationService.cs.

### IAM-07 — Đổi mật khẩu cá nhân (P0, 21/10/2026)

- POST /api/v1/users/me/change-password lấy UserId từ Bearer; không nhận UserId tùy ý, không yêu cầu quyền quản trị. Tài khoản phải active. Body tối đa 4096 byte.
- currentPassword phải đúng hash, newPassword khác mật khẩu cũ, confirmNewPassword khớp. Mật khẩu mới >=8 ký tự, có hoa/thường/số/ký tự đặc biệt; mật khẩu hiện tại/mới tối đa72 byte UTF-8 do bcrypt. Không trim mật khẩu. Sai mật khẩu/validation trả400; tài khoản không khả dụng401; cập nhật cạnh tranh409.
- Khóa hàng user, so hash kỳ vọng trước cập nhật và revoke toàn bộ refresh token trong cùng transaction. Token issuance kiểm tra hash chưa thay đổi sau khi chờ khóa. JWT access token đã cấp KHÔNG bị thu hồi tức thì: tồn tại tới hết hạn. FE xóa access token, quay lại đăng nhập; refresh cookie cũ không còn refresh được.
- Nguồn: ChangePasswordCommand.cs, IdentityStore.cs, UsersController.cs.

### 21/10/2026 — Chặng 1 P0

- Cập nhật WF-04, thêm IAM-07; ReviewActor tách CanReadWard/CanMutate. Manager nhận workflow.queue.read và workflow.read qua migration ManagerWorkflowReadScope, gỡ các grant thao tác của Manager. Không tự cấp role FD cho Manager.
- Comments/version/diff vẫn yêu cầu permission riêng; migration này chỉ cấp hai quyền đọc theo yêu cầu. Danh sách dùng metadata total (không phải totalCount trong ví dụ audit); status READY_TO_SUBMIT chưa có, lọc sẽ không có kết quả. DocumentForm không được mở quyền ghi theo thay đổi này.


### 21/10/2026 — Chặng 2 P1

- WF-03 bổ sung DOCUMENTS_READY → OFFICIALLY_RECEIVED qua CounterReceiptRequests.cs: chỉ CanMutate, đúng phường/assignment và không tự xử lý; policy workflow.receipt.confirm. PaperDossierVerified phải true, notes<=4000 ký tự, appointmentDate nullable nhưng nếu có không được quá khứ. Chuyển trạng thái, ReceivedAt UTC, biên nhận và lịch sử/Outbox trong transaction khóa hồ sơ. Lần hai409. Không thêm approve/reject.
- WF-03 bổ sung DRAFT/NEED_REVISION → CANCELLED qua API chính chủ với workflow.cancel. Trạng thái khác409, không sở hữu404, không xóa dữ liệu. Bản nháp chưa từng nộp có currentVersionNumber=0 sau hủy.
- DB-P1: receipt_number nullable varchar64 unique, received_at/appointment_date nullable timestamptz; migration Workflow 20261021073245_CounterReceipt. Down chặn khi đã có dữ liệu biên nhận hoặc OFFICIALLY_RECEIVED để tránh mất dữ liệu. IAM CounterReceiptPermissions cấp receipt cho FD, cancel cho role đang có workflow.submit; Manager không được cấp quyền tiếp nhận. Cần áp dụng cả hai migration trước dùng endpoint.
- DOC-05: OFFICIALLY_RECEIVED tiếp tục cho phép đọc/xuất PDF như DOCUMENTS_READY; không mở quyền sửa. Preview kế thừa kiểm tra download; chỉ PDF/PNG/JPEG inline, Word415; nosniff/no-store. Alias upload-filled-docx giữ đầy đủ ApplicationId/ChecklistId, ownership và giới hạn DOCX của draft hiện có.
- IAM-P1: X-Client-Type Mobile chỉ chọn cách truyền token, không phải xác thực thiết bị. Mobile login/refresh trả refreshToken JSON, bỏ đọc/ghi cookie; refresh/revoke đọc token body. Web giữ cookie. Request có Origin hoặc Sec-Fetch-Site vẫn qua CSRF; native không có hai header này được miễn CSRF. Rotation/revocation vẫn dùng logic hiện có, access JWT còn hiệu lực tới expiry. Nguồn AuthController.cs, BrowserAuthProtectionAttribute.cs, RefreshTokenCookie.cs.
- PROC-P1: featured chỉ5 bản active theo CreatedAt giảm dần, Id để ổn định thứ tự; projection summary không lấy JSON lớn. Không khẳng định là thủ tục được xem nhiều nhất.
- NOTI-02: consumer chấp nhận OFFICIALLY_RECEIVED, thông báo có tiêu đề cho tiếp nhận/hủy. Draft hủy chưa có mã hồ sơ dùng GUID làm mã trong event để hợp đồng sự kiện hợp lệ; không thay mã hồ sơ trong DB. SMS/Email vẫn hoãn.

### AI-P2-01 — CCCD, tiền kiểm và chat (21/10/2026)

- Nguồn: AIOCR.Application/AssistantContracts.cs; AIOCR.Infrastructure/GeminiAssistant.cs, AuthorizedDocumentSource.cs, ChatService.cs, ChatDbContext.cs; AIOCR.API/Controllers/AssistantController.cs, AssistantRegistration.cs.
- (30/10/2026: API chat completions đã mở cho khách, xem AI-GUEST-01.) Bearer bắt buộc, kiểm tra chữ ký HS256/issuer/audience/expiry/sub GUID; chưa truy vấn access-context để thu hồi JWT tức thì. Không tự thêm role/permission mới; tất cả user có JWT hợp lệ được dùng AI, DocumentForm bảo vệ đọc giấy tờ.
- CCCD frontImage bắt buộc, backImage optional, PNG/JPEG kiểm tra magic bytes,<=8MiB/file,request17MiB. Không lưu CCCD vào DB/log; nội dung gửi Gemini. Chưa giải mã ảnh cục bộ để xác minh toàn vẹn; file hỏng có thể bị provider từ chối. JSON bắt buộc đủ fields, không trùng key; giá trị thiếu null; CCCD12số, ngàyISO, confidence hữu hạn0..1. Output sai502, không bịa kết quả.
- Verify yêu cầu IDs không rỗng, expectedType tùy chọn<=255 và bị bỏ qua; caller token được gửi tới DocumentForm, xác minh tài liệu nằm trong danh sách hồ sơ trước download. Giữ phân quyền owner/officer của service đó, không privileged bypass. Chỉ URL cấu hình, không redirect, response file giới hạn8MiB. PDF/PNG/JPEG; không xử lý DOCX. expectedType lấy từ Title của checklist hồ sơ Workflow qua ChecklistId của giấy tờ DocumentForm, không lấy từ client. Thiếu liên kết/mục không hợp lệ trả409, chưa cấu hình Workflow trả503; không gọi AI khi không có căn cứ. isValid chỉ gợi ý, không ghi checklist, không chứng nhận pháp lý; hạ false khi confidence<0.7/qualityIssues/loại rỗng.
- Chat message1..4000ký tự, wardCode1..50 chữ/số/_/-, không đổi ward giữa phiên. Ward chỉ là ngữ cảnh, chưa xác minh phường. Queries luôn lọc UserId, foreign session404. Lưu cặp User/Assistant trong transaction; lỗi AI rollback, cùng phiên khóa NOWAIT trả409 khi cạnh tranh. Không có idempotency, timeout sau commit cần đọc lại lịch sử. Giữ khóa DB trong tối đa thời gian gọi model; cần cân nhắc pool khi tăng tải.
- chat_sessions/chat_messages thuộc DB AIOCR; FK cascade session->messages, logical UserId không FK chéo IAM; role check User/Assistant, content<=20000; index UserId+CreatedAt, SessionId+CreatedAt. Chưa có delete/retention tự động; migration Down xóa bảng và dữ liệu, không chạy trên DB có lịch sử cần giữ.
- Chat thuần LLM, relatedProcedures rỗng, chưa RAG/vector/citations; chỉ10 tin gần nhất và tin mới gửi model. Không bảo đảm thông tin pháp luật/phí/thời hạn đúng hiện tại. Confidence do model tự đánh giá, chưa hiệu chuẩn.
- Assistant:Enabled mặc địnhfalse, cần Gemini Key/Model; không đổi model/billing hiện có. Chat cần ConnectionStrings:AiOcrDatabase riêng và migration ChatSessions. Database:AutoMigrate opt-in; không migrate mặc định. Cần đồng bộ JWT/CORS với IAM/FE.
- Giới hạn10request/user/phút/replica, chưa globalquota/backplane; Gemini90s, DocumentForm60s; không auto retry. HTTP response Gemini<=1MiB, text<=20000. 400/401/403/404/409/413/415/429/502/503/504 theo API guide. Không lộ upstream body/API key trong ProblemDetails.

### Nhật ký 21/10/2026 — Chặng 3 P2

Thêm AI-P2-01 và tài liệu cấu hình. Chỉ thay đổi local; không áp dụng DB, không gọi Gemini với dữ liệu cá nhân, không triển khai Azure. OCR CCCD không thay đổi danh tính IAM; prevalidation không thay workflow/checklist. API nội bộ đọc thủ tục giữ hợp đồng cũ.

### WF-05 — Hạn tiền kiểm giấy tờ (21/10/2026)

- Workflow sở hữu cách tính; Analytics chỉ phân loại/tổng hợp theo mốc Workflow. Không dùng AppointmentDate, ApprovedAt hay processingTimeSummary làm hạn kiểm tra. Mặc định mới theo chủ dự án:45giờ làm việc, thứHai–thứSáu07:30–16:30 UTC+07, khung liên tục; pause khi yêu cầu bổ sung. Holidays=[] hiện chưa loại ngày lễ, cần cấu hình lịch thực tế và tăng CalendarVersion trước áp dụng.
- FirstSubmittedAtUtc chỉ gán trong submit lần đầu; SubmittedAt cũ vẫn là lần nộp gần nhất. Không backfill hồ sơ cũ bằng ngày hiện tại, lịch hiện tại hoặc ngày hẹn. UNKNOWN/due=null cho dữ liệu cũ. Draft cũ nếu CHƯA nộp và nộp lần đầu sau nâng cấp được chụp chính sách mới.
- Khi Enabled=true, snapshot chính sách và calendar JSONB được lưu cùng transaction với submit; code/version,khung giờ,ngày làm,holidays,PauseOnRevision,WorkingMinutes đi cùng hồ sơ. Không đổi hạn cũ khi cấu hình mới thay đổi. Applicable=false tạo NOT_APPLICABLE; Enabled=false giữ UNKNOWN. Config invalid fail startup, không im lặng gán hạn giả.
- Tất cả timestamps UTC; lịch VN cố định+07. AddWorkingTicks bảo toàn phần giây/ticks và nhảy cuối tuần/ngày nghỉ. Không reset45giờ khi resubmit. Pause ghi PAUSE; Resume cộng số workingticks trong khoảng pause vào due cũ rồi ghi RESUME với dueBefore/dueAfter và actor. Nếu đã quá hạn trước pause, giữ phần trễ. Cancel ghi CANCEL đóng pause, không giả lập resume/hoàn thành.
- DB check: KNOWN cần due/firstsubmit/snapshot/mãphiênbản; UNKNOWN/NOT_APPLICABLE không códue hoặc pause. Index WardCode+DeadlineStatus+DueAtUtc. deadlineHistory JSONB [] mặc định. documentsReadyAtUtc là DTO alias của DocumentsReadyAt cũ; không cần cột timestamp thứ hai. Down migration chặn nếu có chứng cứ deadline mới để tránh xóa audit.
- Quyền/status/locking của submit,revision,resubmit,cancel giữ nguyên; client không được đặt deadline. Detail+list có trường mới, không bỏ fields cũ.
- Nguồn: ApplicationWorkflow.Domain/ReviewDeadline.cs, ApplicationRecord.cs; Application/WorkflowRequests.cs,ReviewHandlers.cs,CounterReceiptRequests.cs,WorkflowContracts.cs; Infrastructure/WorkflowDbContext.cs,ApplicationStore.cs,ApplicationReviewStore.cs; API/Program.cs,appsettings.json.

### ANA-DEADLINE-01 — Đúng/trễ hạn và backlog riêng

- Analytics overview chỉ lấy mẫu completed KNOWN (documentsReadyAtUtc<=due đúng; >due trễ), rate0..100, mẫu0 trảnull. CompletedUNKNOWN và NOT_APPLICABLE ghi riêng và loại mẫu số. Không gộp openOverdue với completedLate.
- Completed cohort theo ngày sẵn sàng trong From–To (UTC+07). Backlog hiện tại cùng phường/thủ tục, không lọc ngày nộp và không phải backlog lịch sử ngàyTo. Open statuses chỉSUBMITTED/UNDER_REVIEW/NEED_REVISION; loạiDRAFT/CANCELLED/legacyAPPROVED/REJECTED/OFFICIALLY_RECEIVED khi không có readiness. Open có pause so due với thời điểm pause để tránh tính thời gian chờ; đãtrễ trướcpause vẫntrễ.
- Snapshot facts qua HTTP internal /internal/analytics/v1/deadlines, servicekey>=32byte cốđịnh và so sánh constant-time. Không truy cập DB chéo service. Manager chỉ lấy ward từ access-context, không nhận ward tùy ý của FE. Query1..366ngày, ward<=50; nguồn>100000rows trả503 không cắt mẫu gây sai tỷ lệ. DTO kiểm tra version,UTC,status,uniqueness và nhấtquán known/due.
- Overview đọc deadline trực tiếp Workflow; totals cũ đọc cache Analytics với Coverage riêng. asOfUtc riêng cho deadline, không khẳng định cùng snapshot với cache. Endpointoverview nay cần Workflow và Analytics:ServiceKey kể cảjobsdisabled; lỗi nguồn không giả0. Deadline đã thêm vào trends/officer/procedure statistics (22/10/2026), không tạo metric cache mới, chưa lưu backlog snapshot lịch sử.
- Nguồn: WorkflowAnalyticsSource.cs,AnalyticsSourceController.cs,Application/DeadlineFacts.cs; AnalyticsSystem.Application/DeadlineStatistics.cs,AnalyticsContracts.cs; Infrastructure/AnalyticsService.cs,AnalyticsWorkflowClient.cs.

### Nhật ký 21/10/2026 — Workflow review deadline

Thêm WF-05/ANA-DEADLINE-01 theo quyết định chủ dự án45giờ,Monday–Friday07:30–16:30, pause khi bổ sung. Migration Workflow mới; không backfill deadline cũ, không đổi hạn hành chính, không chạyGit/DBdeploy. Các chú thích cũ UNAVAILABLE_NO_WORKFLOW_DEADLINE là lịch sử trước lần bổ sung này.


### Bổ sung FB-01 / AI-P2-01 / ANA-DEADLINE-01 — 22/10/2026

- FB-01: giữ unique ApplicationId, quyền chủ và rating1–5; tiếp nhận tại quầy không mất quyền đánh giá. Nguồn: AnalyticsSystem.Infrastructure/AnalyticsService.cs.
- AI-P2-01: DocumentForm vẫn quyết định quyền đọc/tải, AIOCR chuyển tiếp cùng Bearer sang Workflow; fallback API cán bộ chỉ sau API chủ trả403/404. Không mở rộng quyền Manager hoặc cán bộ chưa phân công. ChecklistId lấy từ dữ liệu BE, không nhận từ FE; Title là tên yêu cầu trong snapshot hồ sơ. Response thêm checklistId/expectedType. 409 thiếu liên kết: tải lại đúng mục; 503 thiếu cấu hình: bổ sung Services:ApplicationWorkflow:BaseUrl trên AIOCR. Nguồn: AuthorizedDocumentSource.cs, AssistantController.cs, AssistantContracts.cs, docker/docker-compose.yml.
- ANA-DEADLINE-01: nguồn bổ sung ProcedureId/AssignedOfficerId (hợp đồng cộng thêm trường); dữ liệu thiếu ProcedureId không được gán nhóm mặc định mà báo503. Trends dùng ngày hoàn tất UTC+07, backlog hiện tại riêng; thủ tục/cán bộ hợp nhất nhóm cache và nguồn live để không mất nhóm chưa có cache. Cán bộ null nằm trong unassignedDeadlines; tỷ lệ null khi không có mẫu Known. CompletedMissingDeadline/NotApplicable không nằm trong mẫu số; quá hạn đang mở không gộp completedLate. Nguồn: WorkflowAnalyticsSource.cs, DeadlineFacts.cs, AnalyticsService.cs, DeadlineStatistics.cs, AnalyticsContracts.cs.
- Giới hạn: chưa có lịch sử backlog theo ngày, chưa quy trách nhiệm theo lịch sử điều chuyển, AI không kiểm định tính pháp lý hoặc số bản. Không đổi schema DB, chính sách45giờ/ngày nghỉ hay quyền các API.

Nhật ký22/10/2026: cập nhật ba nhóm quy tắc trên; chỉ BE local và build, không chạy Git/triển khai; nghiệm thu giao diện do FE thực hiện.

### NOTIFY-EMAIL-01 — Email nghiệp vụ và SMS chuẩn bị (22/10/2026)

- Gửi SMTP chỉ khi Email.Enabled và host/from/username/password/contact đủ; thiếu trả Blocked. TLS bắt buộc, timeout gửi15giây. SMTP exception không dừng worker, mã lỗi tách biệt, retry tối đa10 như delivery hiện hành. Sent là SMTP chấp nhận; có thể trùng nếu SMTP nhận nhưng commit DB thất bại. Không có đảm bảo exactly-once, bounce tracking hoặc requeue Blocked tự động.
- Email HTML/plain-text UTF-8, mọi dữ liệu động HTML-encode; CTA chỉ cùng origin Email.FrontendBaseUrl và HTTP(S). Dữ liệu notes từ status history event được kiểm tra thuộc hồ sơ, tên công dân IAM hiện hành. Thiếu dữ liệu không giả lập tên/ngày hẹn. Nội dung broker giữ tối thiểu như cũ; email-context qua HTTP nội bộ X-Analytics-Key>=32byte/no-store; IAM contact API thêm fullName và vẫn khóa hiện hành. Không truy vấn DB chéo service.
- Development sample không chứa mật khẩu. Script local đọc docker/.env vào process và khôi phục biến sau chạy; không in secret, không tự migrate/start Docker. Môi trường phải có các DB/service và khóa khớp. Chạy worker có thể gửi thư thật từ backlog; Codex không tự gửi thư trong lượt này.
- Sms.Enabled=false mặc định; ISmsSender có SmsDeliveryResult. UnconfiguredSmsSender không gọi provider, trả Blocked. Success+Sent mới được đánh Sent, lỗi khác retry; chưa lưu provider ID/webhook. SMS thật chưa hoàn thành.
- Nguồn: AnalyticsSystem.Infrastructure/ExternalNotificationSender.cs, NotificationEmailTemplate.cs, NotificationEmailSource.cs, NotificationDeliveryWorker.cs; Workflow AnalyticsSourceController/WorkflowAnalyticsSource; IAM NotificationRecipients; scripts/start-notifications-local.ps1.

Nhật ký22/10/2026: thêm NOTIFY-EMAIL-01 cho TASK-26 Email trước/SMS sau; giữ hạn chế SMTP trùng và khóa nội bộ. Không đổi schema, không đưa secret vào repo, không thay billing.

Đính chính trạng thái22/10/2026: các đoạn cũ ghi “SMS/Email hoãn” là lịch sử trước TASK-26. Hiện Email đã triển khai template và adapterSMTP/cấu hình local; chưa xác nhận gửi thật. SMS vẫn hoãn, giữ tắt.

### IAM-OTP-01 — OTP mật khẩu và email chào mừng (22/10/2026)

- RegisterCitizenHandler + IdentityStore: tài khoản và hàng welcome cùng transaction; unique userId ngăn tạo trùng hàng, không bảo đảm SMTP exactly-once. Worker retry10, không log recipient/nội dung/credential; timeout15s, TLS, HTML-encode giá trị động, plain-text alternate. Chưa xác thực email khi đăng ký.
- RequestPasswordOtpCommand: EMAIL/SMS, CHANGE_PASSWORD/FORGOT_PASSWORD; SMS400 bảo trì. CHANGE cần JWT chính chủ, FORGOT anonymous; không nhận actorId từ client. Body4KiB, nhận dạng<=255. Cùng tài khoản khóa FOR UPDATE: cooldown60s áp dụng mọi purpose/alias, gửi lại expire mã trước. 202 chung không khẳng định gửi tới inbox; SMTP lỗi expire mã và không lộ account qua nội dung response (không cam kết chống phân tích timing).
- VerifyPasswordOtpCommand: OTP6số,5phút,Attempts<5,IsUsed=false; so constant-time HMAC-SHA256 dùng salt và server key. Sai tăngAttempts commit; dùng thành công ghi mật khẩu/consume/revoke refresh/invalidate mã khác atomically cùng khóa user. Luồng đổi mật khẩu cũ cũng vô hiệu OTP. Không lưu/log mã thô. Password8+ có hoa/thường/số/special,max72byteUTF8, confirmkhớp; lỗi không chứa giá trịpassword.
- Rate limiter10/IP/phút/replica,429+RetryAfter60, không rate-limit phân tán; cooldown và attempts bảo vệ bằng DB. Browser giữ X-CSRF-Protection/Origin; không bypassCSRF cho anonymousOTP. SMS stub, không gửi SMS.
- Access JWT cũ chưa bị thu hồi ngay; refresh đã revoked, FE xóa token và login lại. Email chưa bật/thiếu cấu hình503. KhóaPasswordOtp:HashKey (fallbackJwt:Key)>=32byte, thống nhấtreplicas; thaykey vô hiệu OTPpending. Không cleanup OTP hết hạn tự động.
- Schema iam.user_otps (FKpublic.users,checkattempt0..5,channel/purpose), iam.welcome_emails (uniqueuser). Migration bắt buộc trướccode; chưa chạyDBcloud. Source: UserOtp.cs, UserOtpConfiguration.cs, PasswordOtpCommands.cs, PasswordOtpService.cs, IamEmailSender.cs, WelcomeEmailWorker.cs, RegisterCitizenHandler.cs, IdentityStore.cs, AuthController.cs, Program.cs.

Nhật ký22/10/2026: thêm IAM-OTP-01; không đổi SMTP credential thật, không Git/Cloud; API cũ đổi mật khẩu tiếp tục hỗ trợ, không chuyển toàn hệ thống sang bắtbuộcOTP.


Nhật ký 22/10/2026 — IAM-OTP-01: bổ sung script catch-up docs/sql/iam-catchup-readiness-to-otp.sql cho baseline WorkflowReadinessPermission. Preflight kiểm tra baseline và bảng IAM trong từng transaction, cố định search_path public, giữ lịch sử service khác; không chạy đồng thời auto-migrate. Script thay đổi quyền MANAGER thành read-only theo migration có sẵn, thêm quyền receipt/cancel và bảng OTP/welcome. Không xác nhận dữ liệu cloud chỉ từ việc sinh SQL.


### IAM-SMS-01 — OTP eSMS (22/10/2026)

- ⚠️ Không còn hiệu lực từ 29/10/2026: xem SMS-REMOVE-01.
- Mở kênh SMS của IAM-OTP-01; stub SMS Analytics vẫn không đổi. Số nhận chỉ từ profile tài khoản hợp lệ; normalize 0/84/+84 về dạng0, chấp nhận mobile10số đầu03/05/07/08/09. Không xác minh số còn hoạt động hay chủ thuê bao.
- IIamSmsSender/IamSmsSender: HTTPS endpoint eSMS cố định, không redirect, timeout10s, không tự retry; chỉ CodeResult100 thành công. Log HTTP status hoặc mã lỗi numeric giới hạn4ký tự/loại exception, không raw response/content/OTP/khóa/số điện thoại. Keys chỉ cấu hình môi trường. Provider=eSMS, SmsType2, Sandbox0/1; brand ASCII chữ/số/khoảng trắng1..32. Đổi brand cần duyệt template nhà mạng.
- PasswordOtpService: channel ghi SMS, giữ HMAC-SHA256 có khóa và salt hiện có (không hạ xuống SHA256 thuần). Khóa user, cooldown60s xuyên kênh/purpose, expire challenge cũ,5phút,5lần thử, dùng một lần. Verify lấy challenge mới nhất theo purpose không lọcEMAIL. Lỗi gửi được invalidate và giữ cooldown. Không có bảo đảm exactly-once khi nhà mạng đã nhận nhưng timeout/transaction lỗi.
- Phản hồi SMS có số masked và400 thiếu/sai phone theo yêu cầu nên có thể phân biệt tài khoản tồn tại; không tuyên bố chống enumeration hoàn toàn. Sandbox không gửi thực; CodeResult100 không chứng minh SMS đã đến máy. Cấu hình mẫu disabled/Sandbox1; bật gửi thật phải cung cấp secret và Sandbox0.
- Nguồn: Application/Interfaces/IIamSmsSender.cs; Infrastructure/Security/IamSmsSender.cs, PasswordOtpService.cs; Infrastructure/DependencyInjection.cs; API/appsettings.json; docker/docker-compose.yml, docker/.env.example. Không đổi schema/API routes. Lịch sử22/10/2026: thay hạn chế SMS stub của IAM-OTP-01 bằng tích hợp eSMS, giữ các giới hạn access JWT và rate limit hiện có.


### IAM-SEC-02 — Hoàn thiện bảo mật tài khoản (23/10/2026)
- Thay giới hạn cũ IAM-OTP-01/IAM-SMS-01: SMS khôi phục chỉ dùng số đã xác minh và còn khớp profile. Dữ liệu cũ verified_phone_number=NULL. Xác minh số yêu cầu Bearer + mật khẩu hiện tại + OTP gửi thật tới số mới; không hỗ trợ Sandbox để công nhận sở hữu. HMAC gắn cả target phone/purpose/challenge/user, mã không lưu thô. Profile edit bình thường xóa dấu xác minh khi sửa phone. Không bảo đảm số thuê bao không được tái cấp, không ép mỗi số chỉ gắn một tài khoản.
- PhoneVerificationService và PasswordOtpService dùng user FOR UPDATE, cooldown60s chung, quota10OTP/5SMS rolling24h cấu hình clamp; request provider lỗi đã commit vẫn tính quota. Không quota chi phí toàn cục/theo số across accounts; IP limiter chỉ mỗi replica. Hủy request/transaction lỗi có thể xảy ra sau khi nhà mạng nhận tin; không bảo đảm exactly-once hoặc hạn mức trước lỗi transaction.
- Password recovery202 nội dung đồng nhất cho account không có/thiếu số/chưa verified/cooldown/quota/provider lỗi, không masked phone; không cam kết chống timing analysis. Endpoint chính chủ status mới được trả masked phone.
- users.security_stamp + JWT claim được so tại IAM mỗi request. Hai đường đổi mật khẩu đổi stamp/revoke refresh/invalidateOTP atomically. Token issuance hiện serialize user/password để tránh cấp token hợp lệ bằng hash cũ. Client thiếu stamp bị từ chối access; refresh hợp lệ chưa revoked vẫn có thể lấy token mới.
- SharedKernel/Web/AccountSessionMiddleware được gắn5API sauauthentication: IAM access-context qua HTTP timeout5s, không redirect, fail closed401 hoặc503. ⚠️ Từ 30/10/2026 câu trả lời 200 được cache ngắn theo ACCESS-CACHE-01. Cần Iam:BaseUrl đúng và mạng IAM khả dụng. IAM không tự gọi lại chính mình. Các request đang thực thi không bị hủy; SignalR theo guard hiện hữu trước gửi/hub và polling, không đóng socket tức thì. Tăng phụ thuộc và tải IAM; chưa có revocation cache phân tán.
- Cleanup giữ ít nhất2ngày,mặc định30; mỗi giờ/batch1000 mỗi bảng. Chỉ purge refresh sau hết hạn quáretention, không purge refresh còn hạn dù revoked. Welcome chỉ purge sent, không purge failed/pending. Worker bắt lỗi có logtype, không chứa secrets; nhiều replica có thể cùng cleanup, ExecuteDelete idempotent.
- Migration AccountSecurityHardening thay checkpurpose thêm VERIFY_PHONE, thêm target_phone_number/security_stamp/verified_phone_number. Cần áp dụng trướccode; rollback về check cũ không được khi còn dữ liệu VERIFY_PHONE, cần kế hoạch dữ liệu riêng.
Nguồn: IAM Domain/User.cs,UserOtp.cs; Infrastructure/Security/PhoneVerificationService.cs,OtpLimits.cs,AccountSecurityCleanupWorker.cs,PasswordOtpService.cs,JwtTokenService.cs; Persistence/IdentityStore.cs; API/Controllers/UsersController.cs; SharedKernel/Web/AccountSessionMiddleware.cs; Program.cs5service và cấu hình. Lịch sử23/10/2026: bổ sung IAM-SEC-02, thay phản hồi masked anonymous và hạn chế accessJWT cũ của tài liệu trước; chưa deploy/chưa gửiSMS thật.

Đính chính IAM-SEC-02: IdentityStore khi sửa phone hoặc xóa profile còn vô hiệu mọi OTP SMS chưa dùng/chưa hết hạn cùng transaction; không giữ mã khôi phục gửi tới số cũ.


### NOTIFY-PIPELINE-02 — TASK-25/27 rà soát 23/10/2026
- Outbox cùngtransaction history/comment, publisher confirm/persistent/mandatory; ACK sauInbox insert, PKEventId và unique(SourceEventId,RecipientUserId,Channel) chốngtrùngnotification; deliveries unique(NotificationId,Channel). Không exactonce send: crash sau sideeffect trướccommit cóthểgiao lại.
- Inbox/Delivery rowlock SKIPLOCKED, retry10/Dead; Inbox savepoint rollback partialwrites. Outbox retry mãi với backoff cap300s. Thiếu ward/application tracked khôngtạoevent theo capture hiện hữu; cần dữ liệu ward chuẩn. Người nhận được resolve ở thờiđiểmconsume, không snapshot danh sách toànphường tại thờiđiểmnộp.
- Đã sửa lỗ hổng realtime đa replica: DeliveryWorker transactionpg_notify UUID -> NotificationRealtimeListener trênmọireplica -> guardIAM -> sendlocalconnections. MarkRead cũngpháttínhiệu. LISTEN dùng dedicatedsession, khôngmultiplexing; direct/sessionpool cùngDB, cấu hình NotificationRealtimeDatabase tùychọn. Không hỗ trợ transactionpool choLISTEN, không tựpháthiện poolmode; deployments cần cấu hình đúng.
- NOTIFY tạmthời khôngbền, listenerreconnect5s, pendingbounded10000; tínhiệu mất/overflow hoặc lỗiIAM/send đượclog và clientreload danh sách đãlưu. SentIN_APP khôngchứngminh đãnhận/đãđọc. Không autoACK từclient, không lưu vôhạn eventtrênRAM. Unreadcount tính scope từngconnection; list/read quyền khôngđổi. SignalR nhiều replica cần sticky/appropriateWebSocket transport. Worker cần replica hoạtđộng, không tựwake từDB.
- Chưa có adminreplayAPI/alert tựđộng; SQLrunbook trongapi-guide, không reset/delete history tựđộng. Các hàngDead/Blocked cầnoperator xửlý, EmailSMTP khôngexactonce, SMS Analytics đã bổ sung theo NOTIFY-SMS-01 dưới đây. Ràsoátsource/build không thay thế nghiệmthu trênAzure.
Nguồn: WorkflowOutbox.cs, WorkflowDbContext.cs, RabbitTransport.cs, WorkflowNotificationConsumer.cs, NotificationInboxWorker.cs, NotificationDbContext.cs, NotificationDeliveryWorker.cs, NotificationRealtimeListener.cs, NotificationService.cs, NotificationConnectionGuard.cs, IAM/NotificationRecipients.cs. Lịch sử23/10/2026: thêmNOTIFY-PIPELINE-02; khôngmigration/khôngđổiDTO.

### IAM-SEC-02 — bổ sung chẩn đoán phiên (23/10/2026)
- Iam:BaseUrl phải là HTTP/HTTPS URI tuyệt đối, không chứa userinfo, query hoặc fragment. Sai cấu hình trả 503 auth.session_unavailable; vận hành sửa URL và nạp lại cấu hình.
- Giữ kiểm tra IAM mỗi request, timeout 5 giây, không redirect/cache và không bỏ qua xác minh khi IAM lỗi. 401/403 từ IAM ánh xạ 401; lỗi upstream khác/transport/timeout trả 503.
- Response lỗi bổ sung traceId. Log phân loại nguyên nhân, host/port và upstream status; không ghi Bearer token/body/exception message. Logging chỉ hỗ trợ chẩn đoán, không đảm bảo sửa được sự cố kết nối Azure.
Nguồn: src/BuildingBlocks/WardMate.SharedKernel/Web/AccountSessionMiddleware.cs.
Lịch sử: 23/10/2026 bổ sung chẩn đoán và kiểm tra định dạng BaseUrl cho IAM-SEC-02; chưa xác nhận nguyên nhân runtime trên Azure.

### IAM-SEC-02 — Analytics Azure runtime configuration (23/10/2026)
Analytics trên môi trường Azure hiện tại phải cấu hình Iam__BaseUrl bằng HTTPS FQDN của IAM. Kiểm tra runtime xác nhận hostname ngắn wardmate-iam không phân giải được; đây là giới hạn môi trường đã kiểm chứng, không phải quy tắc chung cho mọi Azure environment. Cập nhật cấu hình trên control plane chưa nạp vào replica cũ trong lần này; stop/start riêng Analytics đã tạo replica mới với URL đúng. Lỗi DNS làm xác minh phiên trả503; không bỏ qua IAM hoặc phân quyền để khắc phục. Nguồn: AccountSessionMiddleware.cs, AnalyticsSystem.Infrastructure/DependencyInjection.cs; xác minh runtime23/10/2026.

### DOC-QR-04 — Tự động gộp đơn PDF và loại bỏ dấu QR trong nội dung văn bản (23/10/2026)
- **Phạm vi & Điều kiện:** Áp dụng cho module DocumentForm khi kết xuất PDF (`GeneratePdfDocumentCommand`) và tra cứu chuyển hướng QR (`GetQrPdfRedirectQuery`).
- **Nội dung ràng buộc:**
  1. Loại bỏ hoàn toàn việc dán ảnh QR vào DOCX/PDF: văn bản xuất ra không bị dán hình ảnh mã QR vào trang cuối.
  2. Tra cứu qua mã QR (`GET /api/v1/public/applications/{applicationId}/pdf-redirect`) chuyển hướng HTTP 302 trực tiếp đến SAS URL trên Azure Blob Storage (thời hạn 15 phút, không cần token).
  3. Với hồ sơ có từ 2 đơn trở lên, hệ thống tự động gộp tất cả các đơn của hồ sơ đó thành 1 file PDF trọn bộ bằng Gotenberg PDF merge (`/forms/pdfengines/merge`).
  4. Lọc bản mới nhất: Quá trình gộp nhóm theo `SubmissionId ?? Id` và chỉ lấy bản PDF mới nhất của từng đơn, không giới hạn số lượng đơn trong hồ sơ và không ghép lặp lại các bản PDF cũ khi người dùng regenerate nhiều lần.
  5. Cập nhật cache: Bản gộp `COMBINED_APPLICATION` được tái sử dụng nếu thời gian tạo lớn hơn hoặc bằng thời gian của tất cả các đơn thành phần; nếu có bất kỳ đơn nào được tạo lại mới hơn, hệ thống sẽ tự động gộp lại bản mới.
- **Nguồn:** `GetQrPdfRedirectQuery.cs`, `GeneratePdfDocumentCommand.cs`, `GotenbergPdfRenderEngine.cs`.

### DOC-QR-05 — QR tạo ngay khi hồ sơ sẵn sàng (09/11/2026)
- **Phạm vi & Điều kiện:** `ApplicationAccess.Check` của DocumentForm, khi Workflow trả hồ sơ `DOCUMENTS_READY` hoặc `OFFICIALLY_RECEIVED` (mọi API đọc dùng `requireReady`: approved-qr, approved-qr/image, generate-pdf, generated-documents). Sau khi đồng bộ đơn `Submitted → ReadyForDownload`, nếu hồ sơ chưa có bản ghi `document.approved_qrs` thì tạo ngay.
- **Quy tắc:** `submission_id` lấy đơn DOCX `ReadyForDownload` nộp sớm nhất; không có đơn DOCX thì `NULL` (migration `20261109073630_ApprovedQrOptionalSubmission`, SQL `docs/sql/documentform-approved-qr-optional-submission.sql`). Unique `application_id` giữ nguyên; trùng do request song song thì bỏ bản sau, lỗi DB khác vẫn trả 503 `document.sync_unavailable`.
- **Giới hạn:** QR không được in vào PDF (giữ DOC-QR-04). Quét QR khi hồ sơ chưa có PDF trả 404 `qr.pdf_not_found`. Workflow không gọi DocumentForm lúc xác nhận; QR chỉ xuất hiện ở lần đầu có người gọi API DocumentForm sau khi hồ sơ sẵn sàng.
- **Nguồn:** `API/Security/ApplicationAccess.cs`, `Domain/Entities/ApprovedQr.cs`, `ApprovedQrConfiguration.cs`, `ApprovedQrService.cs`, `QrLookupQuery.cs`, `ApprovedQrDto.cs`.

### DOC-QR-06 — Tra cứu QR công khai: khớp chính xác, giới hạn tần suất, không nói phê duyệt (10/11/2026)
- **DOC-QR-06a — Khớp chính xác và rate limit.** `GET /api/v1/public/qr-lookup` (query/path) chỉ tìm `approved_qrs`
  theo GUID hồ sơ/đơn (GUID trực tiếp hoặc GUID cuối cùng trong URL, tách theo `/ \ ? & = #`) hoặc đúng nguyên chuỗi
  `qr_code_value`. Bỏ tìm theo chuỗi con: trước bản sửa, `token=https` trả mã một hồ sơ bất kỳ, kết hợp `pdf-redirect`
  công khai cho phép tải PDF có CCCD/địa chỉ người dân. Token > 2.048 ký tự → 400 `qr.token_too_long`. Mọi route
  `/api/v1/public/*` của DocumentForm (qr-lookup, pdf-redirect) giới hạn `PublicQr:MaxRequestsPerMinutePerIp`
  (mặc định 30, 5–1000)/phút/IP → 429 `qr.rate_limited`, `Retry-After: 60`; IP lấy như IAM-01a (`CallerIp`).
- **DOC-QR-06b — Không phải phê duyệt.** `status` = trạng thái đơn DocumentForm viết hoa (thường `READYFORDOWNLOAD`);
  không có đơn thì `DOCUMENTS_READY` (trước đây mặc định `APPROVED`). `message` nói rõ giấy tờ đã được cán bộ kiểm tra,
  không phải văn bản phê duyệt hay kết quả giải quyết thủ tục.
- **Giới hạn còn lại:** ai có link QR (`applicationId`) vẫn mở được PDF qua `pdf-redirect` — đó là thiết kế QR, GUID ngẫu
  nhiên không đoán được. Người không đăng nhập vẫn có thể kích hoạt gộp PDF qua Gotenberg ở `pdf-redirect` (nay bị chặn
  tần suất). Bộ đếm rate limit trong bộ nhớ từng replica; client gọi thẳng DocumentForm có thể giả `X-Forwarded-For`.
- **Nguồn:** `QrLookupQuery.cs`, `QrLookupController.cs`, DocumentForm `Program.cs`, `SharedKernel/Web/CallerIp.cs`.


### Analytics deployment prerequisites — cập nhật 23/10/2026
Migration 20261021031538_AnalyticsMetricsAndCitizenFeedback phải được áp dụng vào AnalyticsDatabase hoặc NotificationsDatabase fallback trước khi phục vụ API metrics/feedback. Thiếu schema analytics gây lỗi truy vấn500 dù health200. Đã áp dụng migration trên Azure, giữ AutoMigrate=false; không chạy migration Notification cùng lúc. JobsEnabled=true cần key Workflow đúng, quyền tạo schema analytics_jobs, worker chạy và kết nối DB; đã xác minh heartbeat và recurring analytics-daily 01:15 Asia/Ho_Chi_Minh. Bật job không có nghĩa historical metrics đã được tổng hợp; dùng rebuild hoặc chờ lịch, FE dựa coverage.
Nguồn: AnalyticsRegistration.cs, AnalyticsDbContext.cs, AnalyticsAggregationJob.cs và migration AnalyticsMetricsAndCitizenFeedback. Lịch sử23/10/2026: xác minh triển khai schema/worker; chưa nghiệm thu authenticatedAPI.

### AIOCR-JWT-01 — Cấu hình JWT bắt buộc của AIOCR (23/10/2026)
- Điều kiện: khi khởi động, AIOCR đọc Jwt:Key; nếu thiếu hoặc dưới 32 byte UTF-8 thì ném InvalidOperationException "Cần khóa Jwt:Key ít nhất 32 byte, giống IAM." và service không chạy. Phạm vi: toàn bộ AIOCR, gồm cả API AI công khai và procedure-extractions nội bộ.
- Issuer/Audience mặc định `wardmate`/`wardmate-client` khi không cấu hình, khớp mặc định IAM (JwtOptions.cs) và các service khác. Biến Jwt__Issuer/Jwt__Audience vẫn ghi đè; phải trùng IAM đang chạy. Kiểm tra token giữ nguyên: HS256, issuer, audience, expiry, chữ ký, sub GUID.
- Lỗi/khắc phục: service không khởi động → đặt Jwt__Key giống IAM (dùng secret, không ghi vào repo). 401 `invalid_token` → khóa/issuer/audience lệch IAM. 503 `auth.session_unavailable` sau khi token hợp lệ → Iam__BaseUrl sai/không kết nối được IAM.
- Giới hạn: chỉ kiểm tra độ dài khóa, không kiểm tra khóa có trùng IAM; Iam:BaseUrl trong appsettings vẫn là localhost cho chạy trực tiếp, môi trường cloud phải đặt Iam__BaseUrl. docs/azure-deployment.md còn ví dụ issuer/audience `WardMate.IAM`/`WardMate.Client` cho IAM; giá trị thực tế trên Azure chưa được xác minh trong lượt này.
- Nguồn: src/Services/WardMate.Services.AIOCR/WardMate.Services.AIOCR.API/AssistantRegistration.cs. Thay cho mô tả "thiếu/sai khóa thì không xác thực được" trong AI-P2-01.
- Lịch sử 23/10/2026: thêm AIOCR-JWT-01; không đổi route/body/status của API AI.

### IAM-STAFF-PROVISION-01 — Tạo tài khoản công vụ bởi IT Admin (23/10/2026)
- Phạm vi: POST /api/v1/accounts/manager và /procedure-manager. Policy AccountManagement + RbacAdministrator + iam.accounts.manage; transaction kiểm tra lại IsAdministrator và HasPermission từ DB để không chỉ tin claim cũ.
- MANAGER cần wardId (null400 iam.ward_required); mọi wardId khác null phải tồn tại (404 iam.ward_not_found). PROCEDURE_MANAGER có thể không gắn phường. Không tự bổ sung ward-scope cho Catalog.
- Validator mới tái dùng chuẩn đăng ký và bổ sung lowercase/digit cho hai API; không đổi validator đăng ký/front-desk. FullName bắt buộc <=255; username/email chuẩn hóa và unique; password >=8/<=72byte UTF-8, hoa/thường/số/đặc biệt.
- Tạo user/profile/đúng một role/audit trong rbac.Exclusive; unique index bảo vệ race với đăng ký công dân ngoài advisory lock. Conflict từ lưu mới được ánh xạ iam.duplicate_account409; không có user/audit một phần sau rollback. Không có migration mới.
- Không nhận role tự do; missing role404 iam.role_not_found. Audit chỉ wardId, targetUserId, roleId, action, không password. Không trả token/hash, không gửi email welcome hay buộc đổi mật khẩu lần đầu.
- Giới hạn: RBAC nâng cao vẫn có thể gán thêm role; quyền tạo front-desk giữ nguyên. Không có bảo đảm cấm đa role toàn hệ thống. Response bỏ null theo serializer hiện hữu.
- Nguồn: IAM Application/Accounts/ProvisionStaffRequests.cs, IManagementScope.cs; Infrastructure/Persistence/StaffAdministration.cs, RbacStore.cs; API/Controllers/StaffAdministrationController.cs.
- Lịch sử: thêm rule IAM-STAFF-PROVISION-01 ngày23/10/2026, không thay các rule cũ.
### NOTIFY-SMS-01 — eSMS thông báo hồ sơ (23/10/2026)

- ⚠️ Không còn hiệu lực từ 29/10/2026: xem SMS-REMOVE-01.

- Thay giới hạn stub Analytics của TASK-26; IAM OTP không đổi. Inbox chỉ tạo SMS khi Sms:Enabled; bật sau không backfill sự kiện đã xử lý. Kênh chỉ dùng recipient đã được pipeline xác định và liên hệ IAM hiện tại, kiểm tra scope phường hiện hữu.
- Cấu hình riêng: Provider=eSMS, SmsType=2, Sandbox=0/1; khóa bắt buộc, brand ASCII chữ/số/khoảng trắng 1..32. Gửi thật còn cần TemplatesApproved=true. Mặc định disabled/Sandbox1; không tự chép secret IAM.
- Mẫu theo status/kind và recipient: chỉ thay ApplicationCode từ event inbox đúng SourceEventId/ApplicationId, code ASCII chữ/số/_/- tối đa80; nội dung ASCII in được 1..459, không giữ placeholder chưa thay. Không gửi tên công dân, ghi chú tự do hay CCCD từ sự kiện. Thiếu/sai mẫu trả Blocked với sms.template_missing/invalid; operator sửa mẫu đã được duyệt. Đây là giới hạn ứng dụng, không cam kết số segment hay giá SMS.
- Số VN 0/84/+84 chuẩn hóa về 10 số đầu03/05/07/08/09; không xác nhận sở hữu hoặc hoạt động của số. Endpoint HTTPS cố định, không redirect, timeout10s, response buffer64KiB. Không log raw response, nội dung, OTP, phone hay secret.
- CodeResult100 là accepted: SMSID hợp lệ lưu external_message_id; provider và is_sandbox được lưu. Sandbox không có SentAt. Accepted thiếu ID không tự retry, lưu sms.accepted_without_id. Không có DLR webhook; Sent không chứng minh máy nhận.
- Trước gửi, commit Dispatching để tránh crash gửi lại tự động. Rejection rõ ràng/validation => Blocked; timeout/HTTP lỗi/kết quả không rõ => Unknown; hủy/crash có thể giữ Dispatching. Các trạng thái này không tự retry. RequestId=deliveryId dạng N chỉ để đối soát, không cam kết exactly-once. Operator cần đối soát trước replay; Email giữ retry cũ. Chưa có quota chi phí toàn cục hoặc API replay.
- Nguồn: Analytics Infrastructure/EsmsNotificationSender.cs, ExternalNotificationSender.cs, NotificationDeliveryWorker.cs, NotificationDbContext.cs, NotificationPipelineModels.cs, DependencyInjection.cs; API/appsettings.json; docker/docker-compose.yml, docker/.env.example. Lịch sử: bổ sung quy tắc này và migration EsmsNotificationDelivery; chưa deploy/chưa gửi SMS.

### WORKFLOW-ASSIGN-01 — Phân công theo lĩnh vực (24/10/2026)

- Thay giới hạn “assignedCategories chỉ hiển thị/lọc” của IAM-05: nay thêm ưu tiên mềm mặc định; không phải ranh giới phân quyền. Scope my-categories mới lọc; không gán lĩnh vực là toàn bộ, Manager bỏ qua scope. Ward và loại hồ sơ tự nộp vẫn bắt buộc. GUID assignee chỉ Manager; query sai400 workflow.validation.
- CategoryId/Name snapshot lúc tạo; dữ liệu cũ giữNULL, không lấy trạng thái Catalog hiện tại làm lịch sử. Tên cán bộ snapshot, thời điểm nullable; assignmentVersion tăng mỗi CLAIM/RELEASE/ASSIGN/TRANSFER. Không reset qua nộp lại.
- Manager cần role + workflow.assign.manage, không mở các policy ghi review cũ. Cán bộ đích phải active/cùng phường/FRONT_DESK_OFFICER, không kiêm Manager, không là người nộp; lấy qua IAM HTTP, không FK liên service. Có cửa sổ thay đổi IAM sau kiểm tra; không cam kết khóa phân tán.
- Release chỉ cán bộ đang phụ trách UNDER_REVIEW, lý do5..500; xóa người/tên/assignedAt, vềSUBMITTED, giữ comments và deadline. Manager giao mới chỉSUBMITTED chưa có người; chuyển chỉUNDER_REVIEW/NEED_REVISION/DOCUMENTS_READY đã có người. Không thay trạng thái khiTRANSFER, không reset/tiếp tục đồng hồ đangpause.
- Mutate FOR UPDATE ghi lịch sử, snapshot phân công và outbox trong cùng transaction. Manager bắt buộc expectedAssignmentVersion>=0; lệch409 workflow.assignment_conflict, người đích hiện tại409 workflow.same_assignee. Lý do sai400 workflow.validation; đích sai422 workflow.invalid_assignee; IAM unavailable503; ngoài phạm vi404. Release hỗ trợ version tùy chọn; yêu cầu cũ không gửi version chỉ được bảo vệ bởi trạng thái/người phụ trách hiện tại.
- Deadline overdue lọc KNOWN + có dueAtUtc + chưa ready + trạng thái tiền kiểm đang mở (SUBMITTED/UNDER_REVIEW/NEED_REVISION) + dueAtUtc < (DeadlinePausedAtUtc nếu đang pause, ngược lại now). Hồ sơ quá hạn trước khi pause vẫn là quá hạn, cùng quy tắc openOverdue của Analytics (ANA-DEADLINE-01). Không coi DeadlineStatus là enum OVERDUE và không đưa UNKNOWN vào mẫu số.
- Event phân côngVersion2 riêng có người cũ/mới/action, không cóPII/reason. Consumer tương thíchVersion1; deployconsumer trướcproducer. Sms templates OFFICER_ASSIGNED/OFFICER_UNASSIGNED riêng, không dùng mẫu trạng thái công dân.
- Event phân công thay event STATUS của cùng thao tác, nên người nhận được chọn theo action (NotificationInboxWorker.AssignmentRecipient): CLAIM → công dân; ASSIGN → công dân + cán bộ mới; TRANSFER → cán bộ mới + cán bộ cũ; RELEASE → cán bộ cùng phường trừ người vừa trả. Cán bộ phải active, cùng phường, không là người nộp. Khi Email:Enabled=true vẫn gửi email cho event phân công tới cùng người nhận; dùng template dự phòng, không lấy STATUS email-context hoặc lý do nội bộ. RELEASE dùng mẫu SMS OFFICER_SUBMITTED cho nhóm cán bộ.
- **WF-ASSIGN-REL-01 (10/11/2026):** RELEASE được thêm cho hồ sơ NEED_REVISION: cán bộ đang thụ lý tự gỡ (`/officer/applications/{id}/release`) hoặc Manager cùng phường gỡ thay (`/manager/applications/{id}/release`, `workflow.assign.manage`, chỉ NEED_REVISION). Trạng thái giữ NEED_REVISION, không ghi status history; ghi RELEASE trong assignment history; deadline giữ nguyên (đang pause). Sự kiện RELEASE lúc NEED_REVISION không báo ai; khi người dân nộp lại, hồ sơ SUBMITTED chưa có cán bộ nên cả phường được báo và ai cũng CLAIM được. Không gỡ thì cán bộ cũ giữ hồ sơ và được báo khi nộp lại. Manager không trả lại hồ sơ UNDER_REVIEW (vẫn chỉ cán bộ thụ lý). PUT `/manager/applications/{id}/assignee` nay chuyển được hồ sơ SUBMITTED đã có cán bộ (nộp lại), giữ SUBMITTED, khớp `DispatchService`. Nguồn: `AssignmentRequests.cs`, `ManagerAssignmentController.Release`, `NotificationInboxWorker.AssignmentRecipient`.
- **WF-ASSIGN-RESUBMIT-01 (16/12/2026, ASSIGN-GAPS-1216):** Khi công dân nộp lại hồ sơ NEED_REVISION mà cán bộ đang phụ trách **đang trong thời gian nghỉ đã duyệt** (đơn APPROVED cùng phường bao trùm thời điểm nộp), hệ thống tự gỡ cán bộ trong cùng giao dịch nộp lại: ghi `RELEASE` vào lịch sử phân công với người thực hiện `Hệ thống` (ActorId rỗng) và lý do cố định, tăng `assignmentVersion`, hồ sơ về SUBMITTED không cán bộ. Ngoại lệ của quy tắc "event phân công thay event STATUS": lần lưu này phát **cả** sự kiện RELEASE **và** sự kiện STATUS SUBMITTED `resubmitted = true` không cán bộ, để Manager và hàng chờ phường được báo theo NOTIFY-RESUBMIT-01 (`WorkflowOutboxCapture.ResubmittedToPool`). Kiểm tra nghỉ đọc trước khi khóa hồ sơ; trong khóa chỉ gỡ nếu hồ sơ vẫn do đúng cán bộ đó phụ trách. Không xét ca làm (ngoài ca vẫn được xử lý hồ sơ đã nhận, WF-CLAIM-SHIFT-01). **Giới hạn:** lúc nộp lại Workflow không có token cán bộ/Manager để hỏi IAM, nên cán bộ bị khóa, rời phường hoặc mất vai trò/lĩnh vực **không** được phát hiện ở bước này — Manager dùng WF-ASSIGN-STRANDED-01. Nguồn: `ReviewHandlers.Handle(ResubmitApplicationCommand)`, `OfficerShiftGuard.AssigneeOnLeave`, `WorkflowOutbox.cs`.
- **WF-ASSIGN-STRANDED-01 (16/12/2026, ASSIGN-GAPS-1216):** Manager (vai trò MANAGER có phường) xem và gỡ hàng loạt hồ sơ "kẹt" ở cán bộ không còn xử lý được. `GET /api/v1/manager/applications/stranded` (policy `workflow.dispatch.read`) trả hồ sơ của phường (không DRAFT, không phải hồ sơ của chính Manager) ở SUBMITTED/UNDER_REVIEW/NEED_REVISION/DOCUMENTS_READY đang có cán bộ, kèm `reasons`: `NOT_IN_WARD` (cán bộ không còn trong danh sách cán bộ phường từ IAM — đã chuyển phường hoặc bị xóa), `ACCOUNT_INACTIVE`, `WARD_MISMATCH`, `ROLE_MISMATCH` (không còn FRONT_DESK_OFFICER), `CATEGORY_MISMATCH` (hồ sơ đã có lĩnh vực mà cán bộ không còn được phân lĩnh vực đó), `APPROVED_LEAVE` (đang nghỉ đã duyệt). Không xét ca làm. Sắp xếp hạn tiền kiểm gần nhất trước. `POST /api/v1/manager/applications/stranded/release` (policy `workflow.dispatch.write`) nhận `applicationIds` 1–50 (bỏ trùng/rỗng) và `reason` 5–500 ký tự; sai → `400 dispatch.invalid_input`. Server tự đọc lại IAM và kiểm lại từng hồ sơ dưới khóa phường + khóa dòng; không tin danh sách FE. Hồ sơ hợp lệ: UNDER_REVIEW → SUBMITTED (ghi status history), SUBMITTED/NEED_REVISION giữ trạng thái; ghi `RELEASE` do Manager, tăng `assignmentVersion`; hạn tiền kiểm không đổi. Bỏ qua kèm mã: `NOT_FOUND`, `NOT_ASSIGNED`, `USE_TRANSFER` (DOCUMENTS_READY — dùng chuyển cán bộ ở `POST /{id}/assignments`), `INVALID_STATUS`, `OFFICER_AVAILABLE` (cán bộ vẫn xử lý được). IAM lỗi → `503 dispatch.dependency_unavailable`. **Giới hạn:** IAM không báo Workflow khi khóa tài khoản/đổi phường, nên không có gỡ tự động hay thông báo chủ động — Manager phải mở danh sách này. Nguồn: `DispatchService.Stranded`/`ReleaseStranded`/`StrandedReasons`, `ManagerDispatchController`.
- **WF-PROC-DRAFT-01 (quyết định của chủ dự án, ghi 16/12/2026):** Hồ sơ nháp tạo từ thủ tục mà sau đó bị ngừng tiếp nhận hoặc đã có phiên bản mới **vẫn được nộp và xử lý** theo snapshot lúc tạo. Đây là hành vi chủ ý, không phải lỗi; không chặn ở bước nộp.
- **DISPATCH-SEARCH-01 (13/11/2026):** `GET /api/v1/manager/applications` nhận thêm `search`, `sort`, `status` (đều tùy chọn; không truyền thì giữ nguyên: không lọc, cũ nhất trước). Phạm vi phường và loại trừ hồ sơ do chính Manager nộp không đổi; lọc chạy sau phạm vi nên Manager phường khác không thấy. `search` ≤ 200 ký tự, tách theo khoảng trắng, tối đa 10 từ (bỏ trùng), mọi từ phải khớp (AND) trong chuỗi `mã hồ sơ + tên thủ tục + tên cán bộ phụ trách` (snapshot trong bảng, không gọi IAM); so khớp bằng `unaccent(...) ILIKE unaccent('%từ%')` nên không phân biệt hoa thường và dấu (đ→d); `\`, `%`, `_` được escape để tìm đúng chữ. `sort` chỉ `createdAt_asc` hoặc `createdAt_desc` (phân biệt hoa thường), luôn kèm `id` cùng chiều. `status` thuộc 9 trạng thái Workflow, không phân biệt hoa thường. `total` đếm sau khi lọc. Sai → 400 `dispatch.invalid_query`. Cần extension PostgreSQL `unaccent` và index `(ward_code, created_at, id)` (migration `DispatchSearch`, SQL `docs/sql/workflow-dispatch-search.sql`). Giới hạn: tìm chứa (`%từ%`) không dùng được index cho phần tìm; phường rất lớn cần thêm index trigram sau. Nguồn: `DispatchService.List/SearchPatterns/InvalidQuery`, `WorkflowDbContext.Unaccent`, `ManagerDispatchController.List`; test `DispatchSearchTests`.
- Lịch sử phân công và lý do là dữ liệu nội bộ: chỉ trả trong response cho cán bộ/Manager. Response API công dân (ApplicationDto.ForApplicant) đặt assignmentHistory = null.
- Gateway phải có route /api/v1/manager/applications/{**catch-all} → ApplicationWorkflow trước route /api/v1/manager/{**catch-all} của IAM; thiếu route này PUT assignee bị chuyển sang IAM và trả 404.
- Đính chính 24/10/2026 (Claude tiếp quản): sửa điều kiện overdue khi pause, chọn người nhận thông báo theo action, ẩn lịch sử phân công với công dân, thêm route gateway. Nguồn bổ sung: Infrastructure/ApplicationReviewStore.cs, Application/WorkflowContracts.cs (AssignmentHistoryDto, ForApplicant), WorkflowRequests.cs, CounterReceiptRequests.cs, ReviewHandlers.cs; Analytics NotificationInboxWorker.cs, EsmsNotificationSender.cs; Gateway appsettings.json, appsettings.Production.json.
- Nguồn: Workflow Application/AssignmentRequests.cs, AssignmentFilters.cs, ReviewHandlers.cs, WorkflowContracts.cs; Infrastructure/ApplicationReviewStore.cs, WorkflowDbContext.cs, WorkflowOutbox.cs, WorkflowDirectory.cs; API/Controllers/ManagerAssignmentController.cs, ApplicationReviewController.cs, WorkflowAccessMiddleware.cs; IAM UserDirectory/IdentityDtos và migrationManagerAssignmentPermission; EventBus/WorkflowEvent.cs; Analytics NotificationInboxWorker/WorkflowNotificationConsumer/EsmsNotificationSender.
- Lịch sử24/10/2026: mở ngoại lệ phân công choManager, giữ cấmreview; thêm bảngapplication_assignment_history và snapshot lĩnh vực. Không tự chạy cloud migration, không gửiSMS, không Git.

### WORKFLOW-ASSIGN-02 — Bảo vệ lý do nội bộ (24/10/2026)

- Bổ sung WORKFLOW-ASSIGN-01: ForApplicant vừa bỏ AssignmentHistory vừa đặt Reason=NULL cho history SUBMITTED→UNDER_REVIEW và UNDER_REVIEW→SUBMITTED. Bảo vệ cả bản ghi cũ mà không phụ thuộc tải đủ assignment history; không xóa lịch sử DB.
- Handler ASSIGN/RELEASE mới chỉ ghi lý do vào application_assignment_history; status history giữ chuyển trạng thái/thời gian/actor nhưng không sao chép lý do. TRANSFER vẫn ghi lịch sử phân công. Cán bộ/Manager có phạm vi hợp lệ vẫn đọc được lý do qua AssignmentHistory.
- Không lọc reason của yêu cầu bổ sung NEED_REVISION hoặc các chuyển trạng thái công khai khác. Không đổi validation, quyền, HTTP status hay schema.
- Đính chính Email: Email.Enabled tạo delivery cho cả sự kiện phân công, dùng template dự phòng khi không có STATUS context; không chứa lý do nội bộ. Giữ pipeline/nhóm người nhận hiện tại.
- Nguồn: Application/WorkflowContracts.cs, AssignmentRequests.cs; Analytics Infrastructure/NotificationInboxWorker.cs, NotificationEmailSource.cs, ExternalNotificationSender.cs. Lịch sử24/10/2026: khắc phục lọt reason qua status history; không migration/deploy/gửi tin trong phiên này.

### WORKFLOW-RESUBMIT-01 — Số lần nộp lại trên summary (24/10/2026)

ApplicationSummaryDto.ResubmitCount là int mặc định0; danh sách công dân, cán bộ và pending đều map giá trị lưu trong DB. Không suy ra từ AssignedOfficerId. Giữ quy tắc ResubmitApplicationCommand tăng bộ đếm khi nộp lại thành công, vềSUBMITTED và giữ cán bộ; assign chuyển sangUNDER_REVIEW. Không đổi schema/validation/quyền. Nguồn: Application/WorkflowContracts.cs, ReviewHandlers.cs; Infrastructure/ApplicationReviewStore.cs, ApplicationStore.cs. Bản đính chính này thay mô tả nullable trước đó riêng cho resubmitCount của summary.

### IAM-CATEGORY-01 — Tính hợp lệ và audit lĩnh vực (24/10/2026)

- Bổ sung IAM-05/WORKFLOW-ASSIGN-01: sau kiểm tra quyền/phạm vi, PUT categories xác minh ID qua full Catalog API, không FK/DB liên service. ID sai400 iam.invalid_categories; lỗi/thiếuconfig Catalog503 iam.catalog_unavailable, rollback. Mảng0..100 ID dương không trùng giữ validator hiện hữu. Không hạn chế quyền nhận hồ sơ khác lĩnh vực.
- Cập nhật và audit trước/sau cùng transaction và advisory lock RBAC1464680777. Audit chỉ khi tậpID thay đổi; actor/target/time cùng actionOFFICER_CATEGORIES_ASSIGNED, không có dữ liệu cá nhân. Không thay quyền đọc audit.
- Worker dùng cùng IAM lock, lấy Catalog mới trong lock rồi xử lý tối đa100 tài khoản có IDmồcôi/lượt. ActionOFFICER_CATEGORIES_RECONCILED actorGuid.Empty đánh dấu system. Định kỳ300s clamp30..86400; Enabled=false dừng worker. Lỗi giữ dữ liệu; không coi lỗi là danh sách rỗng. Không reset hồ sơ/snapshot, không gọi IAM từ transaction Catalog.
- Đồng bộ eventual: Catalog có thể xóa sau kiểm tra và trước commitIAM; worker khắc phục lượt sau. Không đảm bảo liên DB nguyên tử. Catalog giữ chặn xóa khi còn procedure. Danh sách sau dọnrỗng nghĩa mọi lĩnh vực theo D4. ID không được tái sử dụng thủ công ở Catalog; URL phải đúng môi trường và endpoint danh mục đầy đủ, không được thay bằng danh sách phân trang/lọc.
- HTTPtimeout10s, response tối đa1MiB, khôngredirect; JSONnull/IDkhôngdương/trùngID bị từ chối. Không migration. Nguồn: IAM Application/Accounts/ICategoryDirectory.cs; Infrastructure/Persistence/CategoryDirectory.cs, CategoryReconciliationWorker.cs, UserDirectory.cs; DependencyInjection.cs; API/appsettings.json; docker/docker-compose.yml. Lịch sử24/10/2026 thay hạn chế chưa validate/audit/dọn ID mồ côi; chưa deploy/chạy worker thực tế trong phiên này.



### NOTIFY-ADMIN-01 — Quản trị delivery lỗi và đối soát SMS (24/10/2026)
- Phạm vi: chỉ IT_ADMIN (role xác minh qua IAM mỗi request) có `notifications.deliveries.read` để xem và `notifications.deliveries.manage` để gửi lại/đối soát. Không mở cho Manager, cán bộ, công dân.
- Mỗi thao tác ghi: khóa dòng `FOR UPDATE SKIP LOCKED` (delivery đang được worker xử lý → 409 delivery_busy, không chờ rồi ghi đè), so khớp `revision` (lệch → 409 revision_conflict), lý do 5–500 ký tự, rồi ghi audit (trạng thái, attempts, revision, mã nhà cung cấp trước–sau) trong cùng transaction. `revision` và `updated_at` tự đổi mỗi lần lưu delivery qua NotificationDbContext.SaveChangesAsync.
- Gửi lại: chỉ Blocked/Dead; SMS chỉ Blocked (Dead/Unknown/Dispatching phải đối soát trước) để không tự gửi trùng SMS có thể đã đến máy. Bắt buộc xác nhận rủi ro trùng; SMS thật (Sandbox=0) bắt buộc xác nhận chi phí; kênh phải đang bật. Attempts đặt lại 0, giá trị cũ giữ ở audit. Không gửi lại Suppressed.
- Đối soát SMS chỉ ghi kết quả người vận hành đã kiểm tra trên eSMS, không gọi nhà cung cấp. Dispatching chỉ được đối soát sau 15 phút không cập nhật. ACCEPTED cần mã nhà cung cấp và chế độ gửi đã biết.
- Audit `notification_delivery_audits` không có FK cascade tới delivery để giữ bằng chứng; migration Down bị chặn khi bảng audit có dữ liệu.
- Giới hạn: chưa có hạn mức chi phí SMS toàn hệ thống, chưa gửi lại hàng loạt, chưa nhận DLR webhook; Sent không chứng minh điện thoại đã nhận. Gửi lại dùng liên hệ hiện tại của người nhận, không phải liên hệ lúc gửi lần đầu.
- Nguồn: Analytics Application/DeliveryAdministration.cs; Infrastructure/DeliveryAdministration.cs, DeliveryAdminAudit.cs, NotificationDbContext.cs, NotificationPipelineModels.cs, DependencyInjection.cs, Migrations/20261024020118_NotificationDeliveryAdministration.cs; API/Controllers/NotificationDeliveryAdminController.cs; IAM Migrations/20261024090000_NotificationDeliveryAdministration.cs; SharedKernel Web/FeaturePermissions.cs; Gateway appsettings.json, appsettings.Production.json.
- Lịch sử 24/10/2026: Codex bắt đầu; Claude hoàn tất migration Notifications, route gateway, lưu attempts cũ vào audit, chặn rollback xóa audit. Chưa apply DB, chưa deploy, không gửi SMS.


### KB-01 — Knowledge Base: nguồn, nhập và chia đoạn (TASK-28, 24/10/2026)
- Phạm vi quyền: chỉ PROCEDURE_MANAGER hoặc IT_ADMIN có `knowledge.manage`; KnowledgeAccessAttribute hỏi IAM access-context mỗi request (không tin claim JWT cũ). Lỗi IAM → 503 knowledge.iam_unavailable, không mở quyền khi IAM lỗi.
- Nguồn: PROCEDURE (đồng bộ từ API công khai của Catalog, chỉ thủ tục đang áp dụng), MANUAL_TEXT, FAQ, PDF_FILE (chỉ lớp chữ, ≤10 MiB, 1–100 trang, không lưu file gốc; PDF scan bị từ chối 422 knowledge.pdf_no_text). Không đọc DB Catalog; procedure_id là REF logic, không FK liên service.
- Mỗi thủ tục tối đa một tài liệu PROCEDURE (unique index có điều kiện + advisory lock theo procedureId khi đồng bộ). Tài liệu PROCEDURE không sửa tay; PDF chỉ đổi tiêu đề. Đồng bộ cập nhật nội dung nhưng không bao giờ tự bật lại tài liệu đã ngừng dùng; thủ tục biến mất/ngừng áp dụng → tài liệu ngừng dùng. Đồng bộ toàn bộ chỉ ngừng dùng tài liệu khi danh sách Catalog đầy đủ (tối đa 1.000 thủ tục).
- Nội dung chuẩn hóa NFC, bỏ ký tự điều khiển; 20–200.000 ký tự; tối đa 500 đoạn. Chia đoạn tất định (cùng nội dung + chunkingVersion → cùng đoạn): ~1.200 ký tự, ≤1.500, chồng lặp ≤200 ký tự trong cùng mục, không chồng sang mục mới; heading lưu đường dẫn mục. Đổi nội dung thay toàn bộ đoạn trong cùng transaction.
- Sửa/bật-tắt/chia lại: khóa dòng FOR UPDATE + so khớp `revision` (lệch → 409 knowledge.revision_conflict). Không có xóa cứng; ngừng dùng thay cho xóa. Ghi createdBy/updatedBy, không có bảng audit riêng.
- Database AIOCR: bảng knowledge_documents, knowledge_chunks (FK cascade); check source_type, status ('CHUNKED'), PROCEDURE phải có procedure_id. Migration Down bị chặn khi đã có tài liệu.
- Giới hạn: chưa có embedding/vector/pgvector, chưa tìm kiếm, chatbot chưa dùng Knowledge Base (TASK-29); trạng thái chỉ CHUNKED. Không tự đồng bộ khi Catalog đổi thủ tục (phải gọi API đồng bộ). Không kiểm duyệt tính đúng pháp lý của nội dung nhập tay; người quản lý chịu trách nhiệm nguồn. Đồng bộ toàn bộ chạy đồng bộ trong một request, có thể lâu.
- Nguồn: AIOCR Domain/KnowledgeDocument.cs; Application/KnowledgeContracts.cs, KnowledgeChunker.cs, ProcedureKnowledgeText.cs; Infrastructure/ChatDbContext.cs, Knowledge/KnowledgeBaseService.cs, ProcedureCatalogSource.cs, KnowledgePdfReader.cs, Migrations/20261024034956_KnowledgeBase.cs; API/KnowledgeAccess.cs, Controllers/KnowledgeController.cs, AssistantRegistration.cs; IAM Migrations/20261024100000_KnowledgeManagePermission.cs; Gateway appsettings*.json; docker/docker-compose.yml.
- Lịch sử 24/10/2026: thêm KB-01 (TASK-28). Chủ dự án chốt: embedding để TASK-29; nguồn gồm Catalog, văn bản/FAQ, PDF; quyền cho cả PROCEDURE_MANAGER và IT_ADMIN. Chưa apply DB, chưa deploy.
- **KB-01a (10/11/2026, BE-H).** AIOCR đọc `feeAmount`/`estimatedDays` dạng nullable và các trường mới của Catalog. Văn bản
  tri thức thủ tục thêm loại thủ tục, các loại cơ quan, từ khóa, mô tả, yêu cầu/điều kiện, trình tự nguyên văn và bước
  chung, phí/thời hạn theo văn bản dự phòng hoặc nhiều mức, số lượng nguyên văn, mẫu gắn với giấy tờ, kết quả kèm mã, và
  các mục mở rộng (theo thứ tự, sau mục chuẩn). Đồng bộ thủ tục: tiêu đề tri thức cắt còn 500 ký tự (thêm "…"), nội dung
  cắt còn 200.000 ký tự thay vì báo lỗi; không đổi schema AIOCR. Nguồn: `KnowledgeContracts.cs`, `ProcedureKnowledgeText.cs`,
  `KnowledgeBaseService.SyncProcedure`.
- **KB-TITLE-01 (12/11/2026).** Tên thủ tục luôn một dòng. Tên bóc từ ô bảng PDF có thể chứa xuống dòng/tab; trước đây đồng
  bộ tri thức trả 400 `knowledge.validation` ("không chứa ký tự điều khiển") và "Đồng bộ tất cả" đếm các thủ tục này vào
  `failed`. Nay ba chỗ cùng gộp mọi chuỗi khoảng trắng (kể cả `\n`, `\r`, `\t`) thành một dấu cách và cắt hai đầu:
  (1) AIOCR `SyncProcedure` trước khi cắt 500 ký tự và kiểm tra tiêu đề — thủ tục cũ đồng bộ được ngay, không cần sửa tay;
  phép gộp ổn định nên đồng bộ lại vẫn `UNCHANGED`; (2) Catalog `ProcedureInput.ApplyTo` khi tạo, sửa, xuất bản (đè) thủ tục;
  (3) AIOCR bóc tách PDF trả `title` một dòng. Dữ liệu Catalog đã lưu không bị sửa ngược; tên cũ có `\n` chỉ đổi khi thủ tục
  được lưu lại. Ký tự điều khiển không phải khoảng trắng vẫn bị tri thức từ chối. Nguồn: `KnowledgeBaseService.OneLine`,
  `ProcedureInput.OneLine`, `ProcedureAiContract.Normalize`; test `ProcedureTitleOneLineTests`.


### KB-02 — Tìm kiếm vector và chatbot RAG (TASK-29, 24/10/2026)
- Mặc định tắt: `Knowledge:EmbeddingEnabled=false`, `Knowledge:RagEnabled=false`. Khi tắt, worker không gọi provider và chat giữ hành vi cũ (LLM thuần, `grounded:false`). Embedding gọi Gemini bằng `Gemini:Key`, có phí; không tự bật.
- **Azure (12/11/2026, KB-ENABLE-1112):** chủ dự án duyệt bật cả hai trên `wardmate-aiocr` bằng biến môi trường `Knowledge__EmbeddingEnabled=true`, `Knowledge__RagEnabled=true` (appsettings vẫn mặc định `false`; môi trường khác vẫn tắt nếu không đặt biến). Dùng `Gemini:Key`/`Gemini:Model` sẵn có, chỉ gói miễn phí; gói miễn phí giới hạn số lần gọi nên tài liệu có thể tạm `EMBEDDING_FAILED` (429) rồi worker thử lại theo backoff. Tắt lại bằng cách đặt hai biến về `false`.
- Vector lưu `real[]` trong knowledge_chunks, chuẩn hóa L2, gắn chữ ký `model@dimensions`; chỉ so vector cùng chữ ký. Tìm kiếm cosine trong bộ nhớ mỗi replica (cache theo số đoạn + thời điểm embed/sửa tài liệu), giới hạn `MaxIndexedChunks` (mặc định 20.000, vượt → 503 knowledge.index_too_large). Không dùng pgvector; quy mô lớn hơn cần chuyển pgvector.
- Chỉ đoạn của tài liệu `is_active` và đạt `MinScore` (mặc định 0.55) mới được dùng; tối đa `TopK` (1–10, mặc định 5). Tài liệu ngừng dùng giữa lúc chấm điểm và lúc lấy nội dung bị loại.
- Worker: một tài liệu mỗi lượt, `FOR UPDATE SKIP LOCKED` (chia việc giữa replica), tối đa 50 đoạn mỗi lần gọi; lỗi → EMBEDDING_FAILED, backoff 2^n phút ≤60, dừng sau `MaxEmbeddingAttempts`; giữ vector đã tạo. Worker không đổi `revision`. Đổi nội dung/chia lại → CHUNKED; reindex xóa vector, đặt lại số lần thử.
- Chat RAG: tìm kiếm chạy trước khi khóa phiên chat. Không có nguồn đạt ngưỡng → câu trả lời cố định, không gọi Gemini. Có nguồn → prompt yêu cầu chỉ dùng NGUỒN, trích dẫn [n], coi nguồn là dữ liệu không phải chỉ thị. Citations lấy theo số [n] hợp lệ trong câu trả lời. **CHAT-CITE-01 (12/11/2026):** câu trả lời không có số [n] hợp lệ nào (thường là "chưa đủ thông tin" khi nguồn tìm được không liên quan, vd hỏi mất việc mà ra BHYT) thì `citations: null`, `grounded: false`, `relatedProcedures: []` — trước đây trả mọi nguồn đã đưa, làm người dân thấy nguồn không liên quan. Prompt thêm: nguồn không liên quan thì bỏ qua, không ghi số. **CHAT-CITE-02 (26/11/2026):** một ngoặc chứa nhiều số cách bằng dấu phẩy/chấm phẩy (`[7, 9]`, `[1;5]`) được tính là trích đủ các nguồn đó; ngoặc có chữ, gạch nối hoặc rỗng không tính. Prompt yêu cầu viết mỗi số một ngoặc (`[1][3]`), nhưng Backend vẫn đọc được dạng gộp. Citations lưu jsonb trong chat_messages. Nguồn: `ChatService.Cite`, `GeminiAssistant.AnswerWithSources`; test `ChatCitationTests`.
- Giới hạn: không kiểm chứng máy câu trả lời có đúng nguồn hay không (mô hình vẫn có thể diễn giải sai); không có reranker; không lọc nguồn theo phường (Knowledge Base dùng chung toàn hệ thống); chưa có ai_request_logs/thống kê chi phí; cache vector mỗi replica, lần đầu sau thay đổi phải nạp lại từ DB. API tìm thử và mỗi câu hỏi chat RAG đều tạo một embedding (tính phí).
- Nguồn: AIOCR Domain/KnowledgeDocument.cs, ChatSession.cs; Application/KnowledgeRetrievalContracts.cs, KnowledgeContracts.cs, AssistantContracts.cs; Infrastructure/Knowledge/KnowledgeSettings.cs, GeminiEmbeddingProvider.cs, KnowledgeIndexingWorker.cs, KnowledgeRetriever.cs, KnowledgeBaseService.cs; Infrastructure/ChatService.cs, GeminiAssistant.cs, ChatDbContext.cs, Migrations/20261024035926_KnowledgeRetrieval.cs; API/AssistantRegistration.cs, Controllers/KnowledgeController.cs, appsettings.json; docker/docker-compose.yml, docker/.env.example.
- Lịch sử 24/10/2026: thêm KB-02. Cập nhật KB-01: trạng thái tài liệu nay gồm CHUNKED/EMBEDDED/EMBEDDING_FAILED; chatbot dùng Knowledge Base khi bật RagEnabled. Chưa gọi Gemini thật, chưa apply DB, chưa deploy.


- ⚠️ Từ 29/10/2026 phần SMS (đối soát, xác nhận chi phí) đã gỡ theo SMS-REMOVE-01; phần replay IN_APP/EMAIL và audit vẫn áp dụng.

### WORKFLOW-FE-1026 — Danh sách đã nộp, tên người nộp, thống kê phân công, lịch sử thao tác (29/10/2026)

- Danh sách tổng hợp cán bộ/Manager (ListAll) luôn kèm điều kiện `status <> 'DRAFT' AND submitted_at IS NOT NULL`, trước mọi bộ lọc FE. Thay mô tả cũ "trả toàn bộ hồ sơ phường": bản nháp và nháp tự hủy chưa từng nộp không hiện cho cán bộ/Manager; `status=DRAFT` trả rỗng, không lỗi. Pending không đổi.
- `applications.applicant_name` varchar(255) nullable: snapshot `fullName` của IAM access-context lúc nộp/nộp lại (lấy qua middleware, không từ body). Trim, cắt 255; rỗng thì giữ giá trị cũ. Không chứa CCCD/số điện thoại. Hồ sơ cũ NULL; không backfill vì Workflow không đọc DB IAM. Tên có thể khác hồ sơ IAM hiện tại nếu công dân đổi tên sau khi nộp.
- Assignment-summary: chỉ MANAGER + `workflow.assign.manage`, phường từ access-context, loại hồ sơ của chính Manager. Quá hạn dùng chung hàm `Overdue` với bộ lọc `overdue=true` (quy tắc WORKFLOW-ASSIGN-01). activeCount gồm SUBMITTED/UNDER_REVIEW/NEED_REVISION/DOCUMENTS_READY có người phụ trách — rộng hơn đề xuất FE một trạng thái (SUBMITTED sau nộp lại vẫn giữ cán bộ). Số liệu đọc tại thời điểm gọi, không khóa; các COUNT chạy riêng nên có thể lệch nhỏ khi đang có thao tác đồng thời.
- Officer activity: policy `workflow.queue.read`; mặc định officerId = người gọi; officerId khác chỉ cho MANAGER (403 workflow.forbidden). Chỉ hồ sơ của phường hiện tại của người gọi và không phải hồ sơ cán bộ đó tự nộp — cán bộ đổi phường sẽ không thấy lịch sử ở phường cũ. Gộp application_status_history (ChangedBy) và application_assignment_history (ActorId); page ≥ 1, pageSize 1–100, page × pageSize ≤ 5000, from ≤ to, action trong danh sách cho phép; sai → 400 workflow.validation. Gộp trong bộ nhớ tối đa page × pageSize dòng mỗi nguồn; total = tổng COUNT hai nguồn. Index mới (changed_by, created_at) và (actor_id, created_at).
- Access-context: từ 30/10/2026 câu trả lời 200 của IAM được cache ngắn theo ACCESS-CACHE-01 (thay câu "không cache"). Lỗi IAM khi chưa có cache → 503 application.iam_unavailable.
- Nguồn: Workflow Domain/ApplicationRecord.cs (ApplicantName, SnapshotApplicantName); Application/WorkflowContracts.cs, ReviewContracts.cs, WorkflowRequests.cs, ReviewHandlers.cs; Infrastructure/ApplicationReviewStore.cs, ApplicationStore.cs, WorkflowDbContext.cs, Migrations/20261029005650_ApplicantNameAndActivity.cs; API/Controllers/ApplicationsController.cs, ApplicationReviewController.cs, ManagerAssignmentController.cs, OfficerActivityController.cs; Gateway appsettings.json, appsettings.Production.json; docs/sql/workflow-applicant-name-activity.sql.
- Lịch sử 29/10/2026: thêm quy tắc theo yêu cầu FE 26/10 (mục 2–5). Chưa apply DB, chưa deploy, không Git.

### WORKFLOW-COMMENT-01 — Rút nhận xét OPEN có lý do (29/10/2026)

- Bổ sung quy tắc nhận xét/xác nhận sẵn sàng: confirm-readiness vẫn chặn khi phiên bản hiện tại còn nhận xét OPEN (409 application.open_comments). Ngoại lệ mới: cán bộ **đang phụ trách** (FRONT_DESK_OFFICER, `workflow.comments.write`, không kiêm MANAGER, cùng phường, không là người nộp) được chuyển một nhận xét OPEN của phiên bản hiện tại sang WITHDRAWN, kể cả nhận xét của cán bộ trước sau TRANSFER/RELEASE. Chỉ khi hồ sơ UNDER_REVIEW.
- Lý do bắt buộc, trim 5–500 ký tự (400 workflow.validation). Không xóa nội dung, OfficerId, CreatedAt của nhận xét. Ghi withdrawn_by, withdrawn_at, withdraw_reason trong cùng transaction FOR UPDATE của Mutate. CHECK `ck_application_comments_withdrawal`: ba cột này có đủ khi và chỉ khi status = 'WITHDRAWN'; `ck_application_comments_status` thêm WITHDRAWN.
- Lỗi: 403 application.forbidden; 404 application.comment_not_found (không thuộc hồ sơ); 409 application.invalid_status; 409 application.comment_not_open (không OPEN hoặc phiên bản cũ). Không có expectedRevision; khóa dòng hồ sơ và kiểm tra status OPEN đủ chặn rút trùng.
- Hiển thị: công dân chủ hồ sơ không thấy nhận xét WITHDRAWN trong comments/diff; cán bộ/Manager thấy kèm lý do. request-revision không đếm WITHDRAWN; resubmit chỉ đổi OPEN → RESOLVED. Rút không tạo outbox/thông báo, không đổi status, deadline, người phụ trách.
- Giới hạn: không có API hoàn tác rút (muốn giữ lỗi thì tạo nhận xét mới); không giới hạn cán bộ chỉ rút nhận xét của người khác; chưa có thống kê/giám sát số lần rút cho Manager ngoài việc đọc comments.
- Migration 20261029010912_CommentWithdrawal; Down bị chặn khi đã có dòng WITHDRAWN. SQL idempotent: docs/sql/workflow-comment-withdrawal.sql, yêu cầu ApplicantNameAndActivity trước.
- Nguồn: Workflow Domain/ApplicationReview.cs (ApplicationComment.Withdraw); Application/ReviewContracts.cs (WithdrawCommentCommand/Input, CommentDto), ReviewHandlers.cs (Handle WithdrawCommentCommand, Visible), ReviewValidation.cs; Infrastructure/WorkflowDbContext.cs, Migrations/20261029010912_CommentWithdrawal.cs; API/Controllers/ApplicationReviewController.cs.
- Lịch sử 29/10/2026: chủ dự án duyệt hướng rút nhận xét có lý do; thay giới hạn "nhận xét OPEN của cán bộ trước chặn cán bộ mới". Chưa apply DB cloud, chưa deploy, không Git.


### AIOCR-ERR-01 — Phân loại lỗi database của API AI (29/10/2026)

- AssistantExceptionHandler bóc `InvalidOperationException` có `InnerException` là `NpgsqlException` (EF Core bọc lỗi tạm thời kể cả khi không cấu hình retry) rồi mới phân loại. Kết quả: khóa phiên `55P03` → 409 chat.busy; lỗi kết nối/DB → 503 chat.database_unavailable (route /api/v1/ai/knowledge → 503 knowledge.database_unavailable). InvalidOperationException không do DB vẫn → 502 ai.invalid_response như cũ.
- Thay giới hạn ngầm trước đây: 409 chat.busy và 503 database đã ghi trong tài liệu nhưng không xảy ra (đều thành 502).
- Nguồn: AIOCR API/AssistantRegistration.cs (AssistantExceptionHandler). Lịch sử 29/10/2026: phát hiện khi test HTTP local; chưa deploy.


### AIOCR-DOCKER-01 — Cấu hình Docker local cho AIOCR (29/10/2026)

- Profile ai có thêm `aiocr-db` (PostgreSQL 16, 127.0.0.1:5437, volume aiocr-data). Bắt buộc đặt `AIOCR_DB_PASSWORD` khi chạy profile ai; thiếu thì container DB không khởi động. Không bật profile thì biến này không cần.
- `ai-ocr` mặc định dùng aiocr-db (`AIOCR_DATABASE_CONNECTION_STRING` để trống) và `AIOCR_AUTO_MIGRATE=true`; chờ aiocr-db healthy. Đặt connection string khác thì không còn dùng aiocr-db.
- Gateway ghi đè cluster ai-ocr → `http://ai-ocr:8080/`; depends_on ai-ocr `required: false` (cần Docker Compose ≥ 2.20). Không chạy profile ai thì gateway vẫn khởi động, chỉ route AI lỗi.
- Chỉ áp dụng Docker local, không thay cấu hình Azure. Nguồn: docker/docker-compose.yml, docker/.env.example. Lịch sử 29/10/2026: thay ghi chú cũ "không tự tạo PostgreSQL AIOCR trong Compose".


### SMS-REMOVE-01 — Gỡ bỏ SMS (29/10/2026)

- Thay các quy tắc IAM-SMS-01, phần SMS của IAM-SEC-02 (xác minh số, quota 5 SMS/24 giờ), NOTIFY-SMS-01 và phần SMS của NOTIFY-ADMIN-01 (đối soát, xác nhận chi phí). Các quy tắc đó không còn hiệu lực.
- OTP quên/đổi mật khẩu chỉ qua Email: validator chỉ nhận `channel = EMAIL` (400 nếu khác); Email tắt → 503 `iam.email_unavailable`. Hạn mức còn lại: cooldown 60 giây, tối đa `PasswordOtp:MaxRequestsPer24Hours` (mặc định 10) OTP/24 giờ/tài khoản.
- Không còn xác minh quyền sở hữu số điện thoại. Sửa số trong hồ sơ vẫn xóa `VerifiedPhoneNumber` cũ (dữ liệu lịch sử).
- Thông báo chỉ IN_APP và EMAIL. Delivery SMS Pending cũ → Suppressed `sms.removed`; gửi lại delivery SMS → 409 `notifications.channel_removed`.
- Giữ ràng buộc DB `ck_user_otps_channel` và `ck_notifications_channel` có `SMS` để không phải sửa dữ liệu cũ; code mới không ghi `SMS`.
- Nguồn: IAM Application/Commands/PasswordOtpCommands.cs, Accounts/NotificationRecipients.cs; Infrastructure/Security/PasswordOtpService.cs, OtpLimits.cs, Persistence/IdentityStore.cs, Persistence/NotificationRecipients.cs, DependencyInjection.cs; API/Controllers/UsersController.cs, appsettings.json. Analytics Application/DeliveryAdministration.cs; Infrastructure/ExternalNotificationSender.cs, NotificationDeliveryWorker.cs, NotificationInboxWorker.cs, DeliveryAdministration.cs, NotificationPipelineModels.cs, DependencyInjection.cs; API/Controllers/NotificationDeliveryAdminController.cs, appsettings*.json. Đã xóa: IAM IIamSmsSender.cs, IamSmsSender.cs, IPhoneVerificationService.cs, PhoneVerificationService.cs; Analytics EsmsNotificationSender.cs.
- Lịch sử 29/10/2026: chủ dự án quyết định bỏ SMS vì cần giấy phép kinh doanh và chỉ dùng dịch vụ miễn phí. Chưa deploy, không Git.

### STAFFING-01 — Điều phối hồ sơ, Lịch làm/Nghỉ phép và Tham vấn chuyên môn (29/10/2026)

- **Hợp nhất cơ chế phân công:** Sử dụng duy nhất bảng `application_assignment_history` và cột `applications.assignment_version` (bigint) của remote đã triển khai trên Azure. Không tạo bảng `staffing_assignment_history` riêng biệt. Tất cả thao tác CLAIM (cán bộ tự nhận), ASSIGN (giao mới), TRANSFER (chuyển giao), RELEASE (trả lại) đều ghi nhận vào cùng một bảng và tăng `AssignmentVersion`.
- **Lĩnh vực hồ sơ:** Sử dụng cột chuẩn `applications.category_id` (integer) và `category_name` (varchar 255) thay vì `procedure_category_id`.
- **Kiểm tra cán bộ đủ điều kiện (Eligibility):** Cán bộ phải (1) hoạt động (`isActive = true`), (2) thuộc đúng phường của Manager (`wardCode == actor.WardCode`), (3) có vai trò `FRONT_DESK_OFFICER` và không kiêm `MANAGER`, (4) thuộc lĩnh vực của thủ tục (`assignedCategories.Contains(categoryId)`), (5) có quyền `workflow.assign`, (6) không phải là người nộp hồ sơ (`officerId != application.UserId`), (7) có ca làm việc bao trùm thời điểm phân công và (8) không có khoảng nghỉ phép đã duyệt (`APPROVED`) tại thời điểm phân công.
- **Khóa và chống xung đột:**
  - Khóa phân tán cấp phường bằng PostgreSQL transaction advisory lock: `SELECT pg_advisory_xact_lock(hashtext('ward:' || wardCode))`.
  - Khóa dòng hồ sơ bằng `SELECT * FROM applications WHERE id = {id} FOR UPDATE`.
  - Kiểm tra `ExpectedAssignmentVersion` chống ghi đè đồng thời. Nếu phiên bản phân công đã thay đổi, từ chối với lỗi 409 `dispatch.version_conflict`.
- **Ràng buộc ca làm (OfficerShift):**
  - Thời gian bắt đầu ở tương lai: `starts_at_utc > now`.
  - Thời lượng: `ends_at_utc > starts_at_utc` và không vượt quá 24 giờ.
  - CHECK constraint: `ck_shift_range: ends_at_utc > starts_at_utc`.
  - Chống trùng lặp ca làm việc và khoảng nghỉ của cùng cán bộ.
- **Ràng buộc nghỉ phép (OfficerLeave):**
  - Thời gian kết thúc ở tương lai: `ends_at_utc > now`.
  - Khoảng nghỉ tối đa 93 ngày. CHECK constraint: `ck_leave_range: ends_at_utc > starts_at_utc` và `ck_leave_status: status IN ('PENDING','APPROVED','REJECTED','CANCELLED')`.
  - Cán bộ chỉ được hủy yêu cầu `PENDING` của mình, không được tự phê duyệt/từ chối. Manager được duyệt/từ chối yêu cầu `PENDING` hoặc hủy yêu cầu `APPROVED`.
  - Ghi nhận đầy đủ lịch sử quyết định trong `officer_leave_decisions`.
- **Ràng buộc tham vấn (ApplicationConsultation):**
  - Hồ sơ phải ở trạng thái `UNDER_REVIEW` và đã được phân công cho cán bộ chính.
  - Chuyên viên được tham vấn phải khác cán bộ chính, cùng phường, phụ trách cùng lĩnh vực, có quyền `workflow.consultation.respond`, có ca làm và không nghỉ phép.
  - Từ 01/12/2026 (`AllowMultipleSpecialistConsultations`): bỏ ràng buộc `UNIQUE (application_id, specialist_id) WHERE status <> 'CLOSED'` và lỗi `409 consultation.already_open` ở cả `Create` lẫn `Dispatch` — cho phép gửi và điều phối nhiều lượt tham vấn (đồng thời hoặc nối tiếp) cho cùng một chuyên viên trên cùng một hồ sơ kể cả khi phiếu trước đang `OPEN` hoặc `ANSWERED`. Mỗi phiếu tham vấn có `id` và `version` riêng; chuyên viên trả lời 1 lần cho mỗi phiếu (`OPEN` → `ANSWERED`). Vẫn giữ giới hạn tối đa 1 yêu cầu `PENDING_DISPATCH` trên cùng `(application_id, assignment_version)`.
  - Chuyên viên chỉ có quyền xem nội dung/tài liệu hồ sơ khi tồn tại ít nhất một tham vấn chưa đóng (`status <> 'CLOSED'`) và cả phiên bản hồ sơ (`application_version`) lẫn phiên bản phân công (`assignment_version`) đều khớp. Nếu Manager chuyển hồ sơ cho cán bộ khác hoặc người dân nộp lại bản mới, quyền đọc tham vấn tự động hết hiệu lực.
- **Nguồn:**
  - Domain: `ApplicationRecord.cs`, `ApplicationConsultation.cs`, `OfficerAvailability.cs`, `AssignmentRecord.cs`.
  - Application: `DispatchContracts.cs`, `StaffingContracts.cs`, `ConsultationContracts.cs`.
  - Infrastructure: `DispatchService.cs`, `StaffingService.cs`, `ConsultationService.cs`, `DispatchDirectory.cs`, `WorkflowDbContext.cs`, Migration `20261029161554_AddStaffingTablesOnly.cs`, `20261112085434_OfficerConsultationDispatch.cs`, `20261201151433_AllowMultipleSpecialistConsultations.cs`.
  - SQL: `docs/sql/workflow-allow-multiple-specialist-consultations.sql`.
  - API: `ManagerDispatchController.cs`, `StaffingController.cs`, `ConsultationsController.cs`, `WorkflowSecurity.cs`.
  - IAM Migration: `20261029120000_ManagerStaffingPermissions.cs`.
  - Gateway: `appsettings.json` (routes `workflow-manager-applications-v1`, `workflow-manager-applications-root-v1`, `workflow-staffing-v1`, `workflow-staffing-root-v1`).
- **Lịch sử 29/10/2026:** Thêm quy tắc STAFFING-01 hợp nhất staffing vào ApplicationWorkflow và remote.

### ACCESS-CACHE-01 — Cache ngắn hạn access-context của IAM (30/10/2026)

- Quyết định của chủ dự án ngày 30/10/2026: thay quy tắc "không cache access-context" (IAM-SEC-02, WORKFLOW-FE-1026). Mục tiêu giảm số lần gọi IAM và độ trễ mỗi request.
- Phạm vi: mọi lời gọi `GET .../api/v1/users/access-context` từ 5 service (AccountSessionMiddleware ở Workflow, DocumentForm, ProcedureCatalog, Analytics, AIOCR; WorkflowAccessMiddleware; AnalyticsAccess và SignalR hub/guard của Analytics; KnowledgeAccess của AIOCR). IAM không dùng cache này.
- Chỉ cache phản hồi **200** của IAM. 401/403/5xx, timeout và lỗi mạng không được cache: request sau lại hỏi IAM, giữ fail closed khi chưa có cache.
- Khóa cache = SHA-256 của URL + header Authorization; không lưu token thô. Mỗi token có mục riêng, không dùng chung giữa người dùng. Body > 64 KiB không cache. Tối đa 10.000 mục mỗi tiến trình; cache trong bộ nhớ từng replica, không phân tán, không cần Redis.
- Thời gian: `Iam:AccessContextCacheSeconds` (biến môi trường `Iam__AccessContextCacheSeconds`), mặc định 30, giới hạn 0–60; 0 tắt cache.
- **Hệ quả bảo mật đã chấp nhận:** sau khi đổi mật khẩu, thu hồi phiên, khóa tài khoản, đổi vai trò/quyền/phường/lĩnh vực phụ trách, token cũ vẫn được chấp nhận ở các service khác tối đa bằng thời gian cache (mặc định 30 giây). Với SignalR, thêm chu kỳ kiểm tra 15 giây. Tên người nộp (applicant_name) lấy từ access-context cũng có thể trễ tối đa bằng thời gian cache. IAM vẫn kiểm tra ngay với các API của chính IAM. Khi IAM down, request có mục cache còn hạn vẫn đi qua; hết hạn thì 503 như cũ.
- Nguồn: SharedKernel/Web/AccessContextCacheHandler.cs, AccountSessionMiddleware.cs; Program.cs của ApplicationWorkflow.API, AnalyticsSystem.API, AIOCR.API (`AddAccessContextCache`). Lịch sử 30/10/2026: thêm quy tắc; kiểm tra handler bằng chương trình tạm (7/7 + factory), chưa chạy HTTP end-to-end, chưa deploy.

### AI-USAGE-01 — Hạn mức và nhật ký lượt gọi Gemini (30/10/2026)

- Bảng `ai_request_logs` (DB AIOCR): mỗi lần gọi Gemini một dòng gồm `user_id` (null với worker), `operation`, `model`, `outcome` ∈ SUCCESS/FAILED/REJECTED (check `ck_ai_request_logs_outcome`), `error_code`, token (prompt; output = candidates + thoughts; total), `duration_ms` ≥ 0, `item_count` ≥ 1 (check `ck_ai_request_logs_counts`). Không lưu nội dung câu hỏi, câu trả lời, file hay CCCD. Log ghi bằng DbContext riêng nên lượt chat lỗi bị rollback vẫn còn log. Lỗi ghi log chỉ ghi warning, không làm hỏng lượt gọi AI.
- Hạn mức theo ngày UTC+07: mỗi người `Assistant:DailyRequestsPerUser` (mặc định 30, 0–10000, 0 = không giới hạn), toàn hệ thống `Assistant:DailyRequestsTotal` (mặc định 500, 0–1.000.000). Chỉ tính CHAT, CHAT_RAG, CCCD_EXTRACT, DOCUMENT_VERIFY có outcome khác REJECTED; embedding chỉ ghi log. Vượt → 429 `ai.quota_exceeded` / `ai.daily_limit_reached`, Gemini không được gọi, ghi một dòng REJECTED.
- Giới hạn đã biết: đếm không khóa, nhiều request đồng thời sát ngưỡng có thể vượt vài lượt. Không có DB AIOCR thì CCCD/tiền kiểm chạy không giới hạn ngày (chỉ còn giới hạn tốc độ 10/phút). Chưa có job xóa log cũ. Hạn mức này không thay thế hạn mức thật của Google; vượt hạn mức Google vẫn trả 503 `ai.provider_unavailable`.
- `Gemini:MaxOutputTokens` mặc định 4096, giới hạn 256–8192. `finishReason = MAX_TOKENS` → 502 `ai.output_truncated`.
- Báo cáo: GET `/api/v1/ai/knowledge/usage`, quyền như KnowledgeAccess (PROCEDURE_MANAGER/IT_ADMIN + `knowledge.manage`), tối đa 93 ngày.
- Nguồn: AIOCR Domain/AiRequestLog.cs; Application/AiUsageContracts.cs; Infrastructure/AiUsageService.cs, GeminiAssistant.cs, Knowledge/GeminiEmbeddingProvider.cs, ChatDbContext.cs, Migrations/20261030083635_AiRequestLogs.cs; API/AssistantRegistration.cs, Controllers/KnowledgeController.cs, appsettings.json; docs/sql/aiocr-ai-request-logs.sql.
- Lịch sử 30/10/2026: thêm quy tắc; thay hằng số maxOutputTokens 4096 trong code bằng cấu hình. Kiểm tra local bằng harness HTTP (Postgres thật, IAM/Gemini giả) 58/58; chưa gọi Gemini thật, chưa deploy.

### HEALTH-01 — Liveness và readiness (30/10/2026)

- `/health` không kiểm tra phụ thuộc (liveness). `/health/ready` chạy các check gắn tag `ready`, timeout 5 giây mỗi check, trả 503 khi Unhealthy, Degraded vẫn 200. Không xác thực; mô tả không chứa thông tin kết nối.
- DB: `Database.CanConnectAsync` trong scope riêng (IAM, ProcedureCatalog, Workflow, DocumentForm, Analytics hai DbContext, AIOCR khi có connection string).
- RabbitMQ (Workflow, Analytics): `RabbitStatus` giữ kết nối hiện tại của worker; health đọc `IsOpen`, không mở kết nối mới (CloudAMQP Free giới hạn số kết nối). Worker outbox và consumer kiểm tra `IsOpen` mỗi vòng và kết nối lại khi broker rớt, kể cả lúc rảnh (trước đây outbox rảnh chỉ phát hiện khi publish).
- Nguồn: SharedKernel/Web/DependencyHealth.cs; EventBus/RabbitStatus.cs; Workflow Infrastructure/WorkflowOutbox.cs, ProcedureCatalogClient.cs; Analytics Infrastructure/WorkflowNotificationConsumer.cs, DependencyInjection.cs; Program.cs của 6 service.
- Lịch sử 30/10/2026: thay mô tả "/health chỉ là health cơ bản" (TASK-35). Đã chạy thử Workflow local: disabled, connected, broker tắt → 503 disconnected, broker bật lại → connected. Analytics chưa chạy thử runtime. Chưa có lịch sử sức khỏe, cảnh báo tự động, backup/restore drill.

### AI-GUEST-01 — Chatbot không cần đăng nhập (30/10/2026)

- Chủ dự án quyết định chatbot công khai để người dân hỏi mà không cần tài khoản. Chỉ `POST /api/v1/ai/chat/completions` có `[AllowAnonymous]`; CCCD, tiền kiểm, `GET /api/v1/ai/chat/sessions[/{id}/messages]` và Knowledge Base vẫn bắt buộc đăng nhập. Thay câu "Bearer bắt buộc" của AI-P2-01 cho riêng API chat.
- Phiên của khách lưu `chat_sessions.user_id = 00000000-0000-0000-0000-000000000000` (`ChatOwners.Guest`), không cần migration. JWT hợp lệ không thể mang sub rỗng (OnTokenValidated chặn), nên tài khoản không đọc hoặc tiếp tục được phiên khách và khách không dùng được phiên của tài khoản (404 `chat.not_found`). Phiên khách chỉ tiếp tục được bằng `conversationId` (GUID ngẫu nhiên), ai biết ID này đều hỏi tiếp được trong phiên đó; không có API đọc lịch sử phiên khách.
- Token sai hoặc hết hạn trên API chat bị coi là khách (không 401).
- Hạn mức khách: `Assistant:GuestRequestsPerMinute` (mặc định 5, 1–60) theo IP; `Assistant:DailyGuestRequestsPerIp` (mặc định 10, 0–10000, 0 = tắt) theo IP, đếm trong bộ nhớ, không lưu IP vào DB; `Assistant:DailyGuestRequestsTotal` (mặc định 200, 0–1.000.000, 0 = tắt) đếm trong `ai_request_logs` các lượt có `user_id` null. Vượt → 429 không code / `ai.guest_quota_exceeded` / `ai.guest_limit_reached`, Gemini không được gọi. Vẫn chịu `Assistant:DailyRequestsTotal`.
- IP khách = mục đầu tiên của `X-Forwarded-For`, nếu không có thì địa chỉ kết nối. Gateway dùng `UseForwardedHeaders` (chỉ X-Forwarded-For, tin một hop ingress) nên YARP ghi đè header bằng IP thật và bỏ giá trị client tự gửi.
- Giới hạn đã biết: gọi thẳng AIOCR không qua gateway thì giả được IP (ingress AIOCR nên để internal); bộ đếm theo IP mất khi replica khởi động lại và tính riêng cho từng replica; nhiều người dùng chung một IP (NAT, wifi công cộng) chung hạn mức IP. Khi RAG bật, embedding câu hỏi chạy trước bước kiểm tra hạn mức nên lượt bị từ chối vẫn có thể tốn một embedding. Tin nhắn của khách lưu trong DB AIOCR như chat thường, chưa có job tự xóa.
- Nguồn: AIOCR API/Controllers/AssistantController.cs, AssistantRegistration.cs, appsettings.json; Application/AssistantContracts.cs (`ChatOwners`), AiUsageContracts.cs; Infrastructure/AiUsageService.cs, ClientAddress.cs; Gateways/WardMate.YarpGateway/Program.cs.
- Lịch sử 30/10/2026: thêm quy tắc. Kiểm tra local: harness HTTP AIOCR (Postgres thật, IAM/Gemini giả) 23/23; gateway thật + server echo: không header → 127.0.0.1, một hop → IP đó, header giả "6.6.6.6, IP" → chỉ còn IP. Chưa deploy.

## WF-STAFFING-DI-01 — Đăng ký runtime cho staffing (2026-11-01)
- IDispatchService, IStaffingService, IConsultationService dùng Scoped cùng phạm vi DbContext; IDispatchDirectory dùng typed HttpClient.
- IDispatchDirectory dùng Iam:BaseUrl như IWorkflowDirectory (mặc định local http://localhost:5001/), timeout 10 giây, buffer tối đa 2 MiB, không tự theo HTTP redirect. Token được DispatchDirectory gắn riêng từng request; không lưu token dùng chung giữa người dùng.
- Không đổi role, ownership, ward scope hay lifecycle. Thiếu đăng ký gây 500 lúc tạo controller; khôi phục bằng bản build có đăng ký đầy đủ, không sửa dữ liệu DB.
- Nguồn: ApplicationWorkflow.Infrastructure/ProcedureCatalogClient.cs, DispatchDirectory.cs.
- Lịch sử: 2026-11-01 bổ sung quy tắc đăng ký dependency sau khi log Azure xác nhận lỗi tạo ManagerDispatchController.

## DEADLINE-CLOSURE-01 — Lịch đóng cửa và hạn tiền kiểm

Bổ sung ngày 2026-11-01 (Asia/Saigon), liên quan WF-05/ANA-DEADLINE-01:
- MANAGER tạo ngày nghỉ phường từ ward đã xác minh với IAM; IT_ADMIN + `workflow.calendar.manage` tạo ngày toàn quốc. GET IT_ADMIN chỉ đọc toàn quốc. Không tin ward/role từ body. Policy và kiểm tra scope ở service cùng áp dụng.
- Ngày theo UTC+07; tạo từ hôm nay đến hôm nay+366. Cùng ngày chỉ loại giờ từ `effective_from_utc` trở đi. Hủy mềm chỉ khi ngày chưa bắt đầu; lý do trim 1–500 ký tự. Trùng active cùng phạm vi trả 409. Quốc gia trùng phường được lưu, khoảng đóng cửa được hợp nhất trước tính hạn.
- DB Workflow thêm `calendar_closures`; partial unique indexes cho phường/ngày và toàn quốc/ngày, check các cột hủy đồng thời null/non-null, check lý do. IAM thêm permission riêng bằng migration; không thêm FK xuyên database.
- Policy snapshot cũ giữ nguyên. Lịch hiệu lực là snapshot + closure active toàn quốc/phường. Dùng WorkingDays/giờ làm trong snapshot, không mặc định tất cả hồ sơ cùng lịch. Không trừ giờ nghỉ trưa ngoài policy.
- Chỉ tính lại hồ sơ KNOWN, có due, chưa documents_ready_at, trạng thái SUBMITTED/UNDER_REVIEW/NEED_REVISION. Mốc tính là now hoặc thời điểm pause. Due đã quá mốc giữ nguyên; UNKNOWN/NOT_APPLICABLE/hồ sơ kết thúc giữ nguyên.
- Resume bảo toàn số giờ làm còn lại tại pause rồi tính lại từ lúc resume theo cùng lịch, tránh cộng ngày nghỉ hai lần. Sự kiện CLOSURE/CLOSURE_CANCEL ghi vào JSON `applications.deadline_history`, gồm closureId/actor/mốc trước-sau. Không có bảng deadline_history riêng.
- Closure write lấy advisory lock exclusive 1464680778; ApplicationStore.WithLock và ApplicationReviewStore.Mutate lấy shared lock cùng key trước application row lock và đọc lịch trong transaction. Chặn submit/resubmit dùng lịch cũ khi khai báo đồng thời. Closure chỉ sửa deadline nên không lấy ward lock của staffing; các row lock vẫn bảo vệ cập nhật hồ sơ.
- Quốc gia tính lại đồng bộ nhiều phường trong một transaction: có thể chờ khóa/lâu với dữ liệu lớn, chưa có batch/job riêng. Chưa stress-test quy mô lớn. Không tự chặn ca/phân công, không chuyển hồ sơ, không gửi thông báo; đây không phải hạn giải quyết hành chính.
- Lỗi: 400 ngày/lý do; 403 scope; 404 không có ID; 409 trùng/đã hủy/ngày đã bắt đầu. Binding lỗi dùng validation.failed. IAM lỗi vẫn fail closed theo middleware hiện có. Thiếu migration hoặc DB hỏng vẫn có thể gây 500; phải chạy migration đúng DB trước rollout, không che lỗi bằng dữ liệu rỗng.

Nguồn: Domain/CalendarClosure.cs, Domain/ReviewDeadline.cs, Application/CalendarContracts.cs, Infrastructure/CalendarClosureService.cs, ApplicationStore.cs, ApplicationReviewStore.cs, WorkflowDbContext.cs và migration CalendarClosures; API/Controllers/CalendarClosuresController.cs, API/WorkflowSecurity.cs (đều thuộc ApplicationWorkflow); IAM/Persistence/Migrations/20261101060000_WorkflowCalendarPermission.cs.

Lịch sử: 2026-11-01 thêm DEADLINE-CLOSURE-01; giữ nguyên rule ID trước đó. Cập nhật 10/12/2026: thêm bộ lịch nghỉ Việt Nam theo năm `CALENDAR-YEARLY-01`.

### AI-OFFICER-ASSIST-01 — Trợ lý AI kiểm tra hồ sơ cho cán bộ (01/11/2026)

- **Phạm vi:** `POST /api/v1/ai-ocr/applications/{applicationId}/dossier-assist`.
- **Quyền:** chỉ cán bộ đang được phân công. Điều kiện: `assignedOfficerId` = `sub`, và người gọi không phải người nộp. AIOCR lấy thông tin này từ Workflow `GET /api/v1/officer/applications/{id}`.
  - Hồ sơ phải ở `UNDER_REVIEW`.
  - Sai người → 403 `ai.not_assigned_officer`. Sai trạng thái → 409 `ai.application_not_under_review`.
  - MANAGER không dùng được: quyền giám sát không bao gồm quyền thao tác của cán bộ, và DocumentForm chỉ cho cán bộ thụ lý tải DOCX.
  - AIOCR không dùng service key: mọi lần đọc danh sách và tải tệp đều đi qua Workflow/DocumentForm bằng token của cán bộ.
- **Nguồn tệp:**
  - Tờ khai: lấy danh sách bằng `GET api/v1/officer/submissions/by-application/{id}`, tải bằng `.../{submissionId}/download-docx`.
  - Giấy tờ kèm theo: lấy danh sách bằng `GET api/v1/applications/{id}/supporting-documents`, tải bằng `.../supporting-documents/{id}/download`.
- **Xử lý tệp:**
  - DOCX được trích chữ trên server bằng DocumentFormat.OpenXml 3.1.1. Không đọc comment, header, footer; bảng lồng bên trong ô bị bỏ qua.
  - PDF, PNG, JPEG được gửi nguyên tệp cho Gemini.
  - Định dạng khác bị bỏ qua, có ghi `skipReason`.
- **Giới hạn mỗi lần gọi:**
  - 8 tệp được phân tích; mỗi tệp tối đa 8 MiB.
  - Ảnh/PDF: tối đa 5 tệp, tổng tối đa 12 MiB.
  - Chữ trích từ DOCX: tối đa 30.000 ký tự mỗi tệp, 60.000 ký tự tổng.
  - Vượt giới hạn thì bỏ tệp đó, không làm lỗi cả request. Không còn tệp nào để phân tích → 422 `ai.dossier_empty`.
- **Kết quả:**
  - Chỉ để tham khảo: không đổi trạng thái hồ sơ, **không lưu nội dung kết quả**.
  - `ai_request_logs` ghi một dòng `DOSSIER_ASSIST` (người gọi, thời điểm, model, token), không lưu nội dung hồ sơ.
  - `overallAssessment` chỉ nhận `NO_ISSUES_FOUND`, `NEEDS_ATTENTION` hoặc `INSUFFICIENT_DATA`; không có giá trị mang nghĩa phê duyệt hay tiếp nhận.
  - BE hạ `NO_ISSUES_FOUND` thành `NEEDS_ATTENTION` khi kết quả có issue, mục thiếu hoặc `MISMATCH`.
  - Prompt cấm trích dẫn điều luật và cấm kết luận hồ sơ hợp lệ/được duyệt. Nội dung tệp được coi là dữ liệu không tin cậy.
- **Hạn mức:** `DOSSIER_ASSIST` được tính vào hạn mức ngày (AI-USAGE-01) và chịu giới hạn 10 lượt/phút/tài khoản.
- **Lỗi từ Gemini** (áp dụng cho mọi thao tác AI):
  - HTTP 429 → trả 429 `ai.provider_busy` kèm `Retry-After`. Giá trị lấy từ header `Retry-After` hoặc `RetryInfo.retryDelay`, giới hạn 1–120 giây, mặc định 30.
  - HTTP 500/502/503/504 → thử lại 1 lần sau 1 giây; vẫn lỗi thì trả 503 `ai.provider_unavailable`.
  - Không đổi model, không bật billing.
- **Giới hạn đã biết:**
  - Nội dung hồ sơ, kể cả số định danh, được gửi tới Gemini gói miễn phí. Theo điều khoản của Google, dữ liệu gửi qua gói miễn phí có thể được dùng để cải thiện sản phẩm. **Chủ dự án đã chấp nhận rủi ro này ngày 01/11/2026.** CCCD và tiền kiểm hiện cũng gửi dữ liệu tương tự.
  - Kết quả AI có thể sai; cán bộ phải tự đối chiếu.
  - `Gemini:MaxOutputTokens` (mặc định 4096) có thể không đủ cho hồ sơ dài → 502 `ai.output_truncated`.
  - Khi kết quả AI sai cấu trúc, lượt đó vẫn ghi `SUCCESS` trong `ai_request_logs` vì Gemini đã trả lời (giống CCCD và tiền kiểm).
- **Nguồn:**
  - AIOCR Application/DossierAssistContracts.cs; AssistantContracts.cs (`AiFailure.RetryAfterSeconds`).
  - Domain/AiRequestLog.cs.
  - Infrastructure/DossierSource.cs, DocxText.cs, GeminiAssistant.cs, WardMate.Services.AIOCR.Infrastructure.csproj.
  - API/Controllers/AssistantController.cs, AssistantRegistration.cs.
- **Lịch sử 01/11/2026:** thêm quy tắc theo yêu cầu FE. Kiểm tra local bằng harness HTTP (Postgres thật; IAM, Workflow, DocumentForm và Gemini giả; DOCX tạo bằng OpenXml): 30/30. Chưa gọi Gemini thật, chưa deploy.

## SYS-ADMIN-01 — Cấu hình và audit cấu hình Analytics (2026-11-02)

- Phạm vi: 5 API `/api/v1/system/settings*`, `/api/v1/system/audit-logs*` của AnalyticsSystem. Dùng JWT và access-context IAM hiện có, bắt buộc IT_ADMIN. Không mở cho Manager/Citizen, không lấy actor từ body.
- Chỉ cho phép `analytics.lookbackDays`, số nguyên 1–366. Lý do trim 3–500 ký tự; expectedVersion không âm. GET mặc định version=0, giá trị lấy cấu hình môi trường. PUT dùng advisory lock trong transaction và kiểm tra expectedVersion; stale trả409, đọc lại trước khi sửa.
- `analytics.system_settings` và `analytics.audit_logs` cùng AnalyticsDbContext/database. SaveChanges và commit chung: không ghi được audit thì thay đổi cấu hình rollback. Migration tạo check Value 1–366 và index audit `(OccurredAtUtc, Id)`. Audit có trigger cấm UPDATE/DELETE/TRUNCATE; đây không phải chống can thiệp của DB owner/superuser có thể bỏ trigger.
- Audit chứa actor, key, số trước/sau, version, reason, IP peer, trace và UTC. Không ghi token/password/request body. Reason là văn bản do quản trị viên nhập: không có bộ lọc PII tự động, người dùng không đưa thông tin nhạy cảm vào lý do.
- Middleware chỉ ghi metadata trong HttpContext; không suy đoán entity thay đổi từ HTTP status. IP peer có thể là proxy; không tin header X-Forwarded-For do client gửi. Chưa triển khai trusted-proxy forwarding để đảm bảo IP người dùng cuối.
- Audit list: page 1–100000, pageSize 1–100, ngày phải UTC có Z và from≤to; sai trả400. Khóa/ID không tồn tại404. Chưa có audit ingestion/outbox liên service, chưa bao phủ CRUD nghiệp vụ ngoài settings.
- `SystemAdministration:Enabled` mặc định false. Migration `20261102021643_SystemAdministrationAudit` phải được áp dụng trước khi bật; startup kiểm tra pending migrations. Khi tắt, endpoint có quyền trả503, worker tiếp tục dùng cấu hình cũ không đọc bảng mới. Khi bật, worker đọc giá trị DB mỗi lần Refresh; không thay lịch cron, không tự rebuild khi PUT.
- Không có bảo đảm toàn bộ lỗi DB runtime được chuyển thành503; sự cố DB vẫn cần điều tra log. Không đánh dấu TASK-34 toàn hệ thống hoàn tất chỉ từ tính năng này.

Nguồn: AnalyticsSystem Domain/Application/Infrastructure `SystemAdministration.cs`, API `SystemAuditContextMiddleware.cs`, `Controllers/SystemAdministrationController.cs`, `AnalyticsAccess.cs`, `Program.cs`, `AnalyticsDbContext.cs`, `AnalyticsAggregationJob.cs`, migration SystemAdministrationAudit; Gateway appsettings.json/appsettings.Production.json.

Lịch sử: 2026-11-02 thêm SYS-ADMIN-01; giữ nguyên các rule trước. Trạng thái local, chưa deploy Azure. Phạm vi audit liên service và trusted proxy được mở rộng bởi AUDIT-SYSTEM-01 bên dưới; giới hạn bản đầu phía trên chỉ mô tả thời điểm trước phần mở rộng.

## AUDIT-SYSTEM-01 — Audit giao dịch và truyền sự kiện liên service (2026-11-02)

- 37 bảng nghiệp vụ được chỉ định trong 7 migration TransactionalAuditSource có AFTER INSERT/UPDATE/DELETE trigger. Outbox nằm cùng database nguồn, cùng transaction; rollback nghiệp vụ cũng rollback audit, kể cả ExecuteUpdate/Delete và SQL trực tiếp. Không bắt SELECT, login attempt, bảng ngoài danh sách hoặc thay đổi trước migration. UPDATE không đổi dữ liệu không tạo sự kiện; TRUNCATE bảng đã audit bị từ chối, dùng DELETE nếu thực sự cần xóa có dấu vết.
- Mỗi database sở hữu `audit_transport.outbox`; không đọc chéo DB nghiệp vụ. Collector sở hữu `analytics.business_audit_events`. Không tái dùng workflow_outbox/consumer notifications. Source, schema, table và PK được cấu hình cố định; danh sách đầy đủ trong 7 migration `*_TransactionalAuditSource*DbContext`.
- Kết nối EF nhận actor từ sub JWT đã xác thực, IP từ RemoteIpAddress và trace. Luôn ghi lại cả giá trị rỗng lúc mở kết nối để tránh metadata cũ từ pool. Tác vụ nền/SQL trực tiếp có thể không có actor; không giả định danh người dùng. Metadata này không chống DB owner tự đặt session variables hoặc tắt trigger.
- Giá trị mặc định bị che `[REDACTED]`; chỉ ID, trạng thái và nhóm trường kỹ thuật trong allowlist được giữ. Không lưu body/token/password, nội dung DOCX, prompt, file URL hoặc profile trong audit tổng quát. Audit settings riêng vẫn giữ lý do do quản trị viên nhập theo SYS-ADMIN-01. Không được nhập bí mật vào lý do.
- Outbox cấm sửa payload/nguồn/ID/thời gian, cấm xóa chưa gửi và cấm truncate. Sau giao nhận được phép archive/xóa outbox bằng quy trình vận hành riêng; chưa có purge tự động. Bảng collector cấm UPDATE/DELETE/TRUNCATE, không có API sửa/xóa. DB owner/superuser vẫn có thể bỏ trigger: cần runtime DB role riêng khi triển khai.
- Hai GET audit-events chỉ IT_ADMIN qua IAM. Query UTC, from≤to, page 1–100000/pageSize 1–100, source hợp lệ; sai400, không có ID404, không có quyền401/403. Tắt SystemAdministration nhận503; sự cố DB không được cam kết luôn chuyển503.
- POST internal ingestion dùng HMAC SHA256 theo nguồn, timestamp ±5 phút, body tối đa64KiB, không dùng JWT của người dùng. Khóa tối thiểu32bytes. Relay chỉ dùng HTTPS trừ loopback HTTP, không theo redirect. Chữ ký sai401; hợp đồng/redaction sai400; trùng eventId khác nội dung409; body lớn413. Cùng eventId/cùng nội dung được nhận lại không nhân đôi.
- Relay khóa một outbox row bằng FOR UPDATE SKIP LOCKED; chỉ đánh dấu gửi khi nhận200/204. Lỗi giữ lại, retry sau60s; vòng worker2s. Không bảo đảm thời gian giao nhận tối đa hay thứ tự toàn hệ thống. Theo dõi backlog/attempts/last_error để xử lý sự kiện lỗi hợp đồng; không tự bỏ sự kiện lỗi.
- Relay mặc định tắt. Bật `Audit:RelayEnabled` yêu cầu migrations đầy đủ, CollectorUrl và khóa `Audit:SigningKeys:<source>` (fallback SigningKey). Collector cần SystemAdministration bật và khóa `AuditIngestion:Keys:<source>`. Không commit khóa. Không sửa nội dung helper migration đã phát hành; thay đổi sau rollout cần migration mới/version SQL mới.
- `Audit:TrustedProxies` mặc định rỗng: IP là peer, bỏ qua X-Forwarded-For. Chỉ cấu hình IP proxy đã xác minh, một hop; không tin header từ client tùy ý. Nếu hạ tầng nhiều hop cần thiết kế tiếp, không tự suy ra IP thật.

Nguồn: `src/BuildingBlocks/WardMate.Auditing/*`; các migration `TransactionalAuditSource*`; AnalyticsSystem `BusinessAuditController.cs`, `BusinessAuditStore.cs`, `BusinessAuditContracts.cs`, `BusinessAuditEvent.cs`, `BusinessAuditCollector` và các DI/Program tích hợp. Giữ nguyên DB-per-service. TASK-35/36 không thuộc phạm vi này.

Lịch sử: 2026-11-02 bổ sung AUDIT-SYSTEM-01, mở rộng SYS-ADMIN-01; chưa xác nhận Azure hay IAM thật.
## OPS-35-01 — Health/backup history schema (2026-11-03)

Migration SystemOperationsHistory định nghĩa analytics.service_health_logs và system_backup_logs.
Health status chỉ Unknown/Healthy/Degraded/Unhealthy; thời gian phản hồi không âm.
Backup status chỉ Queued/Running/Succeeded/Failed/Verified; kích thước không âm nếu có.
Unique partial index ServiceName khi Queued/Running ngăn hai backup hoạt động cùng tên service.
Đây là ràng buộc schema đã viết, chưa áp dụng runtime; worker/API chưa triển khai.
Nguồn: AnalyticsDbContext.cs và migration 20261103070217_SystemOperationsHistory.

## OPS-35-02 — Health collection (2026-11-03)

SystemHealthWorker chỉ bật khi SystemHealth:Enabled=true; mặc định tắt. Targets phải có 1..20
service, tên <=64 ký tự, HTTPS hoặc HTTP loopback, không credentials/query/fragment.
IntervalSeconds 30..3600, mặc định 300; timeout 5 giây, response tối đa 64KiB, không redirect.
Analytics khởi động từ chối khi còn pending migration và monitoring đã bật.
Transaction advisory lock tránh replica ghi chu kỳ trùng. Lỗi kết nối ghi Unhealthy;
response không đúng JSON health ghi invalid_response. Không lưu body hoặc raw exception.
Mẫu cũ quá hai chu kỳ hiển thị Unknown. API IT_ADMIN và kiểm tra IAM hiện có.
Nguồn: SystemHealth.cs, SystemHealthController.cs, AnalyticsRegistration.cs, Program.cs.
Giới hạn: chưa có alert, retention, backup runner hoặc kiểm tra Docker runtime.

### OPS-35-03 — Durable manual health request (2026-11-03)

POST check-now lưu HealthCheckRequest trước khi trả 202, actor lấy từ IAM access-context.
Advisory lock riêng tuần tự hóa enqueue, gom các yêu cầu đang chờ vào cùng requestId.
Collector hoàn tất request cùng transaction với các observation; rollback giữ request pending.
Không xóa request khi process restart. Worker kiểm tra queue mỗi 5 giây; đo định kỳ vẫn theo
IntervalSeconds. Migration DurableHealthChecks cần áp dụng trước bật worker.
Nguồn: SystemHealth.cs, SystemHealthController.cs, SystemHealthContracts.cs, AnalyticsDbContext.

### OPS-35-04 — Backup request gate (2026-11-03)

SystemBackups:Enabled mặc định false; khi bật API yêu cầu migration đầy đủ ở startup.
POST còn yêu cầu SystemBackups:RunnerProvisioned=true và Blob client đã đăng ký; thiếu Blob trả 503. Runner đã có nhưng chỉ bật khi provision target/storage/tools đầy đủ.
Target lấy từ cấu hình SystemBackups:Targets, không nhận URL/secret từ client.
Actor lấy IAM, reason trim 3..500 ký tự; DB advisory lock + partial unique index bảo vệ enqueue.
Status Queued/Running cùng service trả 409. DTO không lộ storage object/credential.
Nguồn: SystemBackups.cs, SystemBackupsController.cs, AnalyticsRegistration.cs, Program.cs.

### OPS-35-05 — Backup verification and storage integrity (2026-11-03)

POST verify (`/api/v1/system/backups/{id}/verify`) chỉ cho phép trên bản backup có status Succeeded hoặc Verified;
từ chối 409 nếu backup đang Queued/Running, 400 nếu Failed hoặc thiếu StorageObjectName.
Quá trình xác minh bắt buộc tải stream từ Blob, đối chiếu kích thước và SHA-256 với metadata,
giải mã toàn archive bằng `pg_restore --file=-`, stdout bị loại bỏ. Không dùng fallback file local.
Mọi sai lệch checksum trả 400 `system.backup_checksum_mismatch` và cập nhật errorCode vào DB.
Khi hợp lệ, cập nhật status sang Verified và ghi nhận VerifiedAtUtc.
Nguồn: SystemBackups.cs, SystemBackupsController.cs, SystemBackupContracts.cs.

### OPS-35-06 — Retention and crash recovery (2026-11-03)

SystemBackupWorker chạy trong tiến trình API, giữ session advisory lock `(353535,4)` trên kết nối không pooling suốt job.
Chỉ khi giành được lock mới phục hồi Running cũ sang Failed (`worker_restarted_interrupted`); replica không giành được lock bỏ lượt.
Analytics cần kết nối trực tiếp/session, không transaction pooling. Giữ maxReplicas=1; chưa kiểm chứng mất session lock giữa job.
Retention định kỳ:
1. Xóa `service_health_logs` cũ hơn `SystemHealth:RetentionDays` (mặc định 30 ngày).
2. Xóa `system_backup_logs` cũ hơn `SystemBackups:RetentionDays` (mặc định 30 ngày) và xóa file Blob tương ứng.
3. Ràng buộc bảo toàn: LUÔN BẢO LƯU tối thiểu 1 bản backup đã xác minh (`Verified`) mới nhất của mỗi service,
   không bao giờ xóa bản backup bảo vệ này bất kể thời gian tồn tại.
Nguồn: SystemBackupWorker.cs, AnalyticsRegistration.cs.

### OPS-36-01 — Database Indexing, Vector Tuning & API Export Constraints (2026-11-03)

1. **Chỉ mục B-Tree & GIN:** Áp dụng trên 35 bảng của 6 microservices thông qua script `docs/sql/task36-database-optimization-indexes.sql`. Tất cả lệnh tạo index bắt buộc sử dụng `IF NOT EXISTS` và partial index cho các trạng thái đang xử lý (`status NOT IN ('CANCELLED','REJECTED')`) nhằm tiết kiệm kích thước index và tăng tốc độ ghi (INSERT/UPDATE).
2. **Chỉ mục Vector HNSW:** Yêu cầu extension `vector` (pgvector), áp dụng cho bảng `knowledge_chunks` của service `WardMate.Services.AIOCR`. Cột vector 768 chiều (`gemini-embedding-001@768`), toán tử khoảng cách `vector_cosine_ops`, cấu hình `m = 16, ef_construction = 64`, thời gian truy vấn `hnsw.ef_search = 40`.
3. **Cơ chế Dual-Mode Fallback:** Nếu cơ sở dữ liệu PostgreSQL chưa cài extension `vector`, hệ thống tự động fallback sử dụng `KnowledgeVectorCache` in-memory (tải tối đa 20.000 chunks) và tính toán Dot product trên CPU, đảm bảo ứng dụng không bao giờ bị gián đoạn hoạt động.
4. **Bộ sưu tập Postman:** Xuất chuẩn Postman Collection v2.1.0 và Environment tại `docs/postman/`, tích hợp sẵn biến môi trường và kịch bản lưu token tự động sau khi login.
Nguồn: docs/sql/task36-database-optimization-indexes.sql, docs/sql/task36-vector-hnsw-tuning.sql, docs/vector-hnsw-tuning-guide.md, docs/postman/.


### OPS-35-05 — Backup fail-closed correction (2026-11-03)

Worker bắt buộc Blob client và pg_dump; đã bỏ fallback tạo file PGDMP giả.
Verify bắt buộc tải file, so kích thước/checksum và pg_restore --file=- trên file tạm,
áp dụng cả stream không seek. Thiếu pg_restore trả 503; archive lỗi trả 400.
Verified không chứng minh restore dữ liệu thành công. Lỗi xác minh (kể cả mất file/mất Blob client)
xóa VerifiedAtUtc, giữ Succeeded thể hiện upload trước đó và lưu errorCode. Thiếu file 404;
archive/size/hash sai 400; lỗi phụ thuộc/cancel/timeout 503. Không trả lỗi chi tiết storage/credential.
Giới hạn MaxVerifyBytes mặc định 1073741824 bytes, timeout toàn thao tác 5 phút và pg_restore 2 phút.
Verify/retention dùng chung khóa `(353535,5)`; Verify đang bận trả 409 system.backup_verification_busy.
Retention thiếu Blob/xóa file lỗi giữ metadata; object phải thuộc prefix backups/{service}/{id:N}_.
Retention days phải dương. RestoreTestedAtUtc không tự được gán khi Verify.
Lịch sử cập nhật 2026-11-03: bổ sung giới hạn, lock, recovery, kiểm tra Docker local; Azure chưa nghiệm thu.
Nguồn: SystemBackups.cs, SystemBackupWorker.cs.

## NAME-SNAP-01 — Snapshot họ tên để hiển thị (2026-11-08)

- Phạm vi: lịch sử phân công hồ sơ (`application_assignment_history`: `from_officer_name`, `to_officer_name`, `actor_name`), tham vấn (`application_consultations`: `application_code`, `specialist_name`, `requested_by_name`, `closed_by_name`), ngày đóng cửa (`calendar_closures`: `ward_name`, `created_by_name`, `cancelled_by_name`), đánh giá (`citizen_feedback`: `ApplicationCode`, `ProcedureTitle`, `ApplicantName`).
- Điều kiện: lưu tại thời điểm thao tác, lấy từ IAM access context (`officer_name`; IAM `UserDirectory.Access` dùng `Profile.FullName` đã cắt khoảng trắng và fallback `Username` nếu tài khoản chưa có `FullName`), danh bạ cán bộ của Manager, danh sách phường công khai của IAM, hoặc hồ sơ của chính công dân. Không đọc DB chéo service. Tối đa 255 ký tự (mã hồ sơ 50, tên thủ tục 500).
- Chỉ lưu họ tên, không lưu email, số điện thoại, CCCD. Không mở quyền danh bạ (`iam.accounts.read`) cho Front Desk.
- Snapshot không cập nhật khi người dùng đổi tên sau đó. Dữ liệu trước 08/11 để null.
- Lấy tên phường thất bại không chặn việc khai báo ngày đóng cửa (`wardName` null).
- Điền bù `applications.applicant_name` cho hồ sơ cũ: `docs/sql/workflow-applicant-name-backfill.sql`; điền bù `calendar_closures` (`created_by_name`, `cancelled_by_name`, `ward_name`): `docs/sql/workflow-calendar-closure-name-backfill.sql` — vận hành chạy hai bước (IAM → Workflow), chỉ cập nhật dòng còn null/trống (tài khoản đã xóa giữ nguyên null).
- Nguồn: IAM `Persistence/UserDirectory.cs` (`DisplayNameOf`); Workflow `AssignmentRequests.cs`, `ReviewHandlers.cs`, `DispatchService.cs`, `ConsultationService.cs`, `CalendarClosureService.cs`, `WorkflowDirectory.cs`, migration `20261108142645_DisplayNameSnapshots`; Analytics `AnalyticsService.cs`, migration `20261108142818_FeedbackDisplaySnapshots`.
- Lịch sử: 2026-11-08 thêm NAME-SNAP-01, IAM-06a, IAM-06b và mở rộng IAM-05 theo yêu cầu FE (BE-A → BE-E). Build local pass; chưa chạy với DB thật, chưa deploy.
- Lịch sử: 2026-11-10 (AUDIT-FIX-1110) thêm IAM-01a, PROC-01c, PROC-02b, PROC-03c, DOC-QR-06 (a, b); sửa ghi chú PUT ở PROC-03a. Build local pass; chưa deploy Azure, chưa nghiệm thu FE.
- Lịch sử: 2026-11-10 (BE-H) thêm PROC-05 (a–f), WF-01a, DOC-03a, KB-01a, AI-02a; cập nhật giới hạn độ dài ở PROC-01, PROC-02, PROC-03, PROC-04. Build local pass; migration Catalog/Workflow/Analytics chưa chạy trên Azure, chưa deploy, chưa nghiệm thu FE.
- Lịch sử: 2026-11-12 — DispatchService.cs: Manager nhập reason bắt buộc tối đa 2000 ký tự, lịch sử lưu tối đa 500 ký tự. Sai đầu vào trả 400 dispatch.invalid_input; sửa lý do rồi gửi lại.
- Lịch sử: 2026-11-12 (AI-02b) thêm AI-02b: bóc tách thủ tục chia theo "Trường hợp N:", dòng giấy tờ nhiều mẫu, tên biểu mẫu; BE cảnh báo khi thiếu trường hợp. Build 0/0, test 102/102; chưa deploy AIOCR, chưa chạy thử AI thật.
- Lịch sử: 2026-11-12 (KB-TITLE-1112) thêm KB-TITLE-01: tên thủ tục gộp về một dòng ở đồng bộ tri thức, lưu Catalog và bóc tách AI. Build 0/0, test 106/106; chưa deploy AIOCR/Catalog.
- Lịch sử: 2026-11-12 (KB-ENABLE-1112) KB-02 ghi nhận bật EmbeddingEnabled/RagEnabled trên Azure AIOCR bằng biến môi trường; không đổi code.
- Lịch sử: 2026-11-12 (CHAT-CITE-1112) KB-02 thêm CHAT-CITE-01: câu trả lời không trích nguồn nào thì không trả citations, grounded false; prompt bỏ qua nguồn không liên quan. Build 0/0, test 109/109; chưa deploy AIOCR.

### STAFFING-01 — bổ sung ngày 12/11/2026: yêu cầu hỗ trợ từ người đang nhận hồ sơ

Chỉ cán bộ đang phụ trách hồ sơ UNDER_REVIEW cùng phường, khác người nộp, có quyền workflow.consultation.request mới được yêu cầu. Câu hỏi và nội dung trả lời/đóng không được trống, tối đa 4000 ký tự. Mỗi phiên bản phân công chỉ có một yêu cầu chờ điều phối; bản chụp đã nộp và phiên bản phân công phải còn phù hợp. Manager chọn một cán bộ khác có quyền phản hồi, đúng lĩnh vực, đúng phường và đang sẵn sàng theo lịch. Chỉ cán bộ được chọn mới được trả lời. Lời đáp không đổi người phụ trách. Với yêu cầu do A khởi tạo, chuyển giao cần B đồng ý nhận, Manager quyết định, kiểm tra lại điều kiện nhận việc và phiên bản. Ghi việc chuyển người, lịch sử phân công và đóng tham vấn trong cùng giao dịch. Tham vấn không tự tạm dừng thời hạn hồ sơ. Khi gặp 409 tải lại trạng thái; khi gặp 422 xem điều kiện cán bộ và giữ A hoặc chọn cách điều phối khác.

Nguồn: ApplicationConsultation.cs, ConsultationService.cs, DispatchService.cs, WorkflowDbContext.cs và WorkflowSecurity.cs thuộc ApplicationWorkflow; migration OfficerConsultationRequestPermission thuộc IAM. Lịch sử: 12/11/2026 mở rộng STAFFING-01 cho chiều cán bộ → Manager → cán bộ tư vấn; 01/12/2026 bỏ ràng buộc `already_open` (`20261201151433_AllowMultipleSpecialistConsultations`) cho phép tham vấn cùng chuyên viên nhiều lần trên một hồ sơ kể cả khi phiếu cũ chưa đóng.
- Lịch sử: 2026-11-12 (NOTIFY-READALL-1112) thêm NOTIFY-READALL-01: hub MarkAllRead(before?) đánh dấu đã đọc theo đúng phạm vi GetUnreadCount. Build 0/0, test 113/113; chưa deploy Analytics.
- Lịch sử: 2026-11-12 (MOBILE-1112) thêm mục "Mobile, ảnh đại diện và chatbot" với PROFILE-AVATAR-01, DOC-HEIC-01, PUSH-01, MOBILE-01, CHAT-QUALITY-01, CHAT-FEEDBACK-01. Build 0/0, test 145/145; chưa chạy SQL, chưa deploy IAM/DocumentForm/AnalyticsSystem/AIOCR.

## Mobile, ảnh đại diện và chatbot (MOBILE-1112, 12/11/2026)

- **PROFILE-AVATAR-01 — Ảnh đại diện.** Mọi tài khoản đăng nhập tự đổi/xóa ảnh của mình (`PUT/DELETE /api/v1/users/me/avatar`), không cần quyền riêng; tài khoản bị khóa (IsActive=false) báo `iam.user_not_found`. Tệp vào ≤ 10 MB, nhận diện định dạng bằng chữ ký đầu tệp (JPEG, PNG, WebP, HEIC/HEIF), không tin đuôi tệp hay Content-Type. Ảnh vượt 12.000 px mỗi cạnh hoặc 80 triệu điểm ảnh bị từ chối (chống "bom giải nén"). Server xoay theo EXIF, xóa mọi metadata (GPS, máy chụp), nền trong suốt thành trắng, cắt giữa thành vuông 512×512, lưu JPEG chất lượng 85 trong bảng `user_avatars` (DB IAM, ràng buộc ≤ 512 KB, xóa theo tài khoản). `users.avatar_updated_at` làm phiên bản trong `avatarUrl`. Quyền xem `GET /api/v1/users/{id}/avatar`: chính chủ; người có vai trò khác REGISTERED_CITIZEN xem mọi ảnh; người dân xem ảnh người có vai trò cán bộ. Không được xem và chưa có ảnh cùng trả 404 để không lộ ai có ảnh. Giới hạn: chưa giới hạn số lần đổi ảnh; ảnh không qua kiểm duyệt nội dung. Nguồn: IAM `Application/Profiles/AvatarRequests.cs`, `Infrastructure/Persistence/AvatarStore.cs`, `API/Controllers/AvatarsController.cs`, `BuildingBlocks/WardMate.Imaging/ImageProcessor.cs`; migration `20261112161559_UserAvatar`; SQL `docs/sql/iam-user-avatar.sql`.
- **DOC-HEIC-01 — Ảnh chụp từ điện thoại.** Giấy tờ kèm theo nhận thêm `.heic/.heif/.webp`; server đổi sang JPEG (xoay EXIF, xóa metadata, cạnh dài ≤ 3000 px), lưu tên `.jpg`, `contentType image/jpeg`, kích thước sau đổi. Ảnh không đọc được trả 400 `document.unsupported_file_type`. JPEG/PNG/PDF/DOC(X) giữ nguyên hành vi cũ (không xóa metadata). Đọc CCCD và tiền kiểm AI nhận thêm WebP/HEIC/HEIF, gửi thẳng cho Gemini, không đổi định dạng. Giới hạn 20 MB/tệp không đổi. Nguồn: DocumentForm `UploadSupportingDocumentCommand.NormalizeImage`; AIOCR `GeminiAssistant.MobileImageMime`.
- **PUSH-01 — Thông báo đẩy (FCM).** Tắt mặc định (`Push:Enabled=false`); bật cần `Push:Fcm:ProjectId`, `Push:Fcm:ClientEmail`, `Push:Fcm:PrivateKey` (secret, chỉ dùng FCM miễn phí). Token thiết bị (`push_devices`, DB thông báo): 20–1024 ký tự, không khoảng trắng; platform ANDROID/IOS/WEB; token duy nhất toàn hệ thống — đăng ký lại bởi tài khoản khác thì chuyển chủ; mỗi tài khoản giữ 10 thiết bị mới nhất; gỡ chỉ token của chính mình. Khi giao IN_APP thành công (đã qua kiểm tra người nhận/phạm vi phường như cũ) và Push bật, worker xếp thêm một dòng giao kênh `PUSH` (một dòng/thông báo, thông báo cũ hơn 1 ngày không đẩy). Gửi tới mọi thiết bị của người nhận; token bị FCM báo hết hạn/không hợp lệ thì xóa; không còn thiết bị → Suppressed; Push tắt hoặc thiếu cấu hình → Blocked; FCM lỗi tạm → thử lại theo lịch cũ (tối đa 10 lần). Gửi lại thủ công (`replay`) kênh PUSH bị chặn khi Push tắt. Giới hạn: chưa kiểm thử với dự án Firebase thật; FCM nhận tin không có nghĩa là người dùng đã thấy. Nguồn: AnalyticsSystem `Infrastructure/PushNotifications.cs`, `NotificationDeliveryWorker.cs`, `DeliveryAdministration.cs`, `API/Controllers/MobileController.cs`; migration `20261112161946_PushDevices`; SQL `docs/sql/analytics-push-devices.sql`.
- **MOBILE-01 — Cấu hình app.** `GET /api/v1/system/app-config` công khai, chỉ đọc cấu hình `MobileApp:*` và `Push:Enabled`, cache 5 phút; giá trị rỗng trả null. So sánh phiên bản do app tự làm. Deep link (`/.well-known/assetlinks.json`, `apple-app-site-association`) do FE/hosting phục vụ trên tên miền Web, Backend không phục vụ. Giới hạn đăng nhập theo IP (30/phút) giữ nguyên; mạng di động dùng chung IP có thể chạm giới hạn — theo dõi lỗi 429 sau khi có app, khóa theo tài khoản (10 lần sai/15 phút) vẫn áp dụng.
- **DB-POOL-01 — Giới hạn kết nối database (cấu hình triển khai).** Supabase session pooler chỉ cho 15 kết nối mỗi project. IAM, ProcedureCatalog và AnalyticsSystem dùng chung một project nên chuỗi kết nối phải có `Maximum Pool Size` (IAM 4, ProcedureCatalog 3, AnalyticsSystem 3) và `Connection Idle Lifetime=30`, mỗi app `max-replicas` 1. AnalyticsSystem có thể mở nhiều pool (EF, Hangfire) cộng kết nối nghe thông báo và khóa sao lưu, tối đa khoảng 8. Vượt 15: API trả 500, `/health/ready` trả 503, log có `EMAXCONNSESSION`; xử lý bằng cách giảm pool hoặc số bản chạy, không khởi động lại liên tiếp. Đây là cấu hình trên Azure, code không tự kiểm tra. Nguồn: `docs/azure/rebuild-from-export.sh`, `NotificationRealtimeListener.cs`, `SystemBackupWorker.cs`, `AnalyticsRegistration.cs`.
- **CHAT-QUALITY-01 — Chatbot hỏi lại và gợi ý.** Mô hình trả JSON `{answer, needsClarification, suggestedQuestions}`; thiếu trường/sai kiểu/answer rỗng hoặc > 8000 ký tự → 502 `ai.invalid_response`. Gợi ý được làm sạch: tối đa 4 câu, mỗi câu 1–150 ký tự, bỏ trùng, bỏ ký tự điều khiển. Prompt yêu cầu: xác định đúng nhu cầu; câu hỏi mơ hồ/nhiều trường hợp → hỏi lại MỘT câu, nêu ngắn các khả năng (chỉ những gì có trong nguồn khi dùng RAG); khi rõ → câu đầu trả lời thẳng, các mục ngắn có thông tin, lời lẽ đời thường ~250 từ; còn điểm chưa chắc → kết thúc bằng câu hỏi kiểm tra lại; câu ngoài phạm vi hành chính → từ chối lịch sự. Tìm nguồn: câu hỏi dưới 12 từ được ghép với câu hỏi trước của cùng người trong cùng cuộc trò chuyện (≤ 300 ký tự) để hiểu câu tiếp nối. Không có nguồn đạt ngưỡng → câu cố định `ChatService.NoSourceAnswer` (*"Mình chưa tìm thấy hướng dẫn phù hợp cho câu hỏi của bạn…"*), không gọi Gemini, không gợi ý. Gọi Gemini có deadline tổng `Gemini:TotalTimeoutSeconds` (từ 02/12/2026: mặc định 150 giây, giới hạn 10–155 giây; xem AI-TIMEOUT-01) ngắn hơn timeout HttpClient và `ActivityTimeout` của YARP để kịp trả `504 ai.timeout`. Lưu `needs_clarification`, `suggested_questions` (jsonb) trên tin nhắn. Giới hạn: hỏi lại/gợi ý là hướng dẫn cho AI, Backend không kiểm chứng nội dung có đúng hay không; chưa chạy thử với Gemini thật sau thay đổi. Nguồn: AIOCR `GeminiAssistant.StyleGuide/ParseReply/Generate`, `ChatService.RetrievalQuery/NoSourceAnswer`.
- **CHAT-CONTEXT-01 — Đủ mục của thủ tục khớp nhất (26/11/2026).** Chỉ áp dụng cho chatbot (`expand: true`); "Tìm thử nguồn" (`/knowledge/search`) giữ nguyên xếp hạng TopK. Sau khi lấy TopK đoạn đạt ngưỡng, với tài liệu của đoạn xếp đầu, Backend thêm: (1) mọi đoạn còn lại của cùng mục mà kết quả đã chạm tới (mục dài bị cắt thành nhiều đoạn); (2) theo từ trong câu hỏi: "giấy tờ/hồ sơ/thành phần/chuẩn bị…" → mục "Thành phần hồ sơ"; "phí/lệ phí/bao nhiêu tiền" hoặc "bao lâu/thời hạn/thời gian/có kết quả" → khối thông tin chung (đoạn đầu) và "Cách thức thực hiện"; "trình tự/các bước/nộp ở đâu" → "Trình tự thực hiện". Có nhận chữ không dấu. Thêm tối đa 6 đoạn và 9.000 ký tự, theo thứ tự trong tài liệu, không lặp; không gọi thêm AI (một truy vấn DB). Đoạn thêm vẫn là nguồn đánh số [n] bình thường. Prompt thêm: câu hỏi nhiều ý trả lời từng ý; liệt kê đủ mọi dòng Thành phần hồ sơ; thiếu một ý thì nói riêng ý đó chưa có trong nguồn, không khẳng định thủ tục không có. Giới hạn: chỉ mở rộng tài liệu xếp đầu (câu hỏi so sánh hai thủ tục không được bổ sung thủ tục thứ hai); nhận ý hỏi bằng từ khóa, câu diễn đạt khác có thể không được nhận; chưa kiểm với Gemini thật. Nguồn: AIOCR `Application/KnowledgeContext.cs`, `Knowledge/KnowledgeRetriever.Search`, `ChatService.Complete`, `GeminiAssistant.AnswerWithSources`; test `Aiocr/KnowledgeContextTests`.
- **CHAT-FEEDBACK-01 — Đánh giá câu trả lời.** Chỉ đánh giá tin nhắn Assistant thuộc cuộc trò chuyện của người gọi (khách đánh giá tin của phiên khách); khác → 404 `chat.message_not_found`. `reason` thuộc WRONG_INFO, NOT_WHAT_I_ASKED, HARD_TO_UNDERSTAND, MISSING_INFO, OTHER (bỏ qua khi `helpful=true`); `comment` ≤ 1000 ký tự, không ký tự điều khiển (trừ xuống dòng/tab); sai → 400 `chat.invalid_feedback`. Đánh giá lại ghi đè. Danh sách cho quản lý tri thức cần `knowledge.manage` + vai trò PROCEDURE_MANAGER/IT_ADMIN, trang 1–100000, cỡ 1–100. Giới hạn: endpoint đánh giá không có giới hạn tần suất riêng; đánh giá không tự sửa kho kiến thức. Nguồn: AIOCR `ChatService.Feedback/ValidateFeedback/FeedbackList`, `AssistantController`, `KnowledgeController`; migration `ChatQualityFeedback`; SQL `docs/sql/aiocr-chat-quality-feedback.sql`.
- Lịch sử: 2026-11-13 (DISPATCH-SEARCH-1113) thêm DISPATCH-SEARCH-01: search/sort/status cho danh sách điều phối Manager. Build 0/0, test 152/152; chưa chạy SQL, chưa deploy Workflow.
- Lịch sử: 2026-11-26 (WF-CASE-1126) thêm WF-CASE-01: giấy tờ chung + giấy tờ theo trường hợp; AI để giấy tờ chung `caseCode` null, dòng có điều kiện không bắt buộc; đổi câu cảnh báo AI-02b. Build 0/0, test 244/244; chưa deploy AIOCR.
- Lịch sử: 2026-11-26 (CHAT-CITE-1126) KB-02 thêm CHAT-CITE-02: đọc nhiều số nguồn trong một ngoặc. Build 0/0, test 229/229; chưa deploy AIOCR.
- Lịch sử: 2026-11-26 (CHAT-CONTEXT-1126) thêm CHAT-CONTEXT-01: chatbot kèm đủ mục Thành phần hồ sơ/phí/thời hạn của thủ tục khớp nhất cho câu hỏi gộp nhiều ý. Build 0/0, test 225/225; chưa deploy AIOCR.
- Lịch sử: 2026-11-17 (DOC-FILEVER-1117) thêm mục DOC-FILEVER-01: tệp theo lần gửi và so sánh tờ khai. Build 0/0, test 158/158; chưa chạy SQL, chưa deploy DocumentForm/Workflow/Gateway.

## DOC-FILEVER-01 — Tệp theo lần gửi và so sánh tờ khai (17/11/2026)

- **Ghi tệp theo lần gửi.** Ngay sau khi kiểm giấy tờ và trước khi tạo lần gửi (nộp lần đầu hoặc nộp lại), Workflow gọi DocumentForm `PUT /api/v1/applications/{id}/file-versions/{CurrentVersionNumber+1}` bằng token người nộp. DocumentForm chỉ nhận khi người gọi là chủ hồ sơ, hồ sơ DRAFT/NEED_REVISION và số lần gửi đúng bằng lần kế tiếp theo Workflow; vì vậy khi lần gửi đã tạo (hồ sơ sang SUBMITTED) không ai sửa được bản ghi của lần đó. Gọi lại cùng số (nộp thất bại rồi nộp lại) thay toàn bộ bản ghi cũ của số đó trong một lần lưu. Lỗi ở bước này **không chặn việc nộp** (Workflow chỉ ghi log) — lần gửi đó thiếu dữ liệu tệp.
- **Nội dung bản ghi** (`document.submission_file_versions`): mỗi tờ khai DOCX (`SUBMISSION`, kèm dữ liệu ô điền nếu là tờ khai trực tuyến) và mỗi giấy tờ chưa xóa (`SUPPORTING_DOCUMENT`) của hồ sơ: mục, tên/kích thước/kiểu tệp, URL blob, SHA-256, thời điểm sửa tệp nguồn. Duy nhất theo (hồ sơ, lần gửi, loại, id nguồn). SHA-256 tính bằng cách đọc blob; blob đã ghi ở lần trước (cùng URL) dùng lại giá trị cũ. Blob không còn → SHA-256 rỗng.
- **Blob cũ.** Lưu tờ khai/giấy tờ mới luôn tạo blob mới và không xóa blob cũ (đã kiểm `SaveDraftSubmissionCommand`, `SaveOfficerAnnotatedDocxCommand`, xóa giấy tờ là xóa mềm), nên tệp của lần gửi trước vẫn tải được. Chưa có cơ chế dọn blob: dung lượng tăng theo số lần gửi lại; chính sách dọn khi hồ sơ đóng/hủy chưa làm.
- **Quyền xem.** Liệt kê, tải, so sánh: chỉ cán bộ đang thụ lý (không phải người nộp) hoặc cán bộ được tham vấn hồ sơ (`ApplicationAccess.Officer`). Người nộp không xem được tệp lần gửi cũ qua các API này. Tải theo id kiểm tra id thuộc đúng hồ sơ.
- **So sánh tờ khai.** Theo từng ô điền khi cả hai lần có dữ liệu ô điền; ngược lại theo đoạn văn DOCX (đoạn khác rỗng, gồm ô bảng, gộp khoảng trắng, tối đa 2.000 đoạn) bằng dãy con chung dài nhất; đoạn xóa liền đoạn thêm ở cùng chỗ được ghép thành "sửa". Chỉ trả dòng thay đổi; cùng SHA-256 → rỗng. Giới hạn: mẫu DOCX sau khi điền không còn ô định danh nên so theo đoạn chỉ cho biết đoạn nào đổi, không gắn tên trường; định dạng (đậm, màu) và hình ảnh không được so.
- **Thời điểm tải lên.** `GET /applications/{id}/contents` trả thêm `createdAtUtc`/`updatedAtUtc` cho tờ khai và giấy tờ.
- Nguồn: DocumentForm `Domain/Entities/SubmissionFileVersion.cs`, `Application/FileVersions/FileVersionRequests.cs`, `API/Controllers/FileVersionsController.cs`, `API/Security/ApplicationAccess.cs` (`Officer`, `CurrentVersion`), `Application/Queries/GetApplicationContentsQuery.cs`; Workflow `API/DocumentContentsClient.cs` (`CaptureFiles`), `ApplicationsController.Submit`, `ApplicationReviewController.Resubmit`; Gateway `appsettings*.json`; migration `20261117144843_SubmissionFileVersions`; SQL `docs/sql/documentform-submission-file-versions.sql`; test `FileVersionTests`.
- Lịch sử: 2026-11-23 (PROC-LEGAL-1123) thêm PROC-LEGAL-01: căn cứ pháp lý 4 cột, các cột nullable, chuẩn hóa ngày từ AI. Build 0/0, test 195/195; chưa deploy Catalog/AIOCR.

## Sửa lỗi sau rà soát UI ngày 18–25/11/2026 (FIX-UIREVIEW-1125)

- **DISPATCH-DRAFT-01 — Bản nháp ngoài phạm vi điều phối.** Danh sách, chi tiết, ứng viên và lịch sử phân công của Manager chỉ xét hồ sơ cùng phường, không phải của chính Manager và **khác `DRAFT`**. `status=DRAFT` trả 400 `dispatch.invalid_query`. Trước đây bản nháp chưa gửi của công dân hiện trong "Điều phối hồ sơ". Nguồn: Workflow `Infrastructure/DispatchService.InScope`.
- **DOC-READ-WARD-01 — Cán bộ cùng phường được xem tài liệu (chỉ đọc).** Đường đọc dùng chung của DocumentForm (`ApplicationAccess.Read`: contents, danh sách tờ khai cho cán bộ, xem/tải giấy tờ, PDF đã sẵn sàng) và đường tải đọc tờ khai `GET /api/v1/officer/submissions/{submissionId}/download-docx` (`ApplicationAccess.OfficerSubmission(..., allowReadOnly: true)`) chấp nhận cán bộ khi Workflow trả hồ sơ qua `/officer/applications/{id}` (Workflow đã giới hạn cùng phường và quyền đọc phường), hồ sơ **không phải `DRAFT`** và **không phải của chính cán bộ**, hoặc khi Workflow xác nhận quyền đọc tham vấn (`CheckConsultationAccess`). Cán bộ thụ lý vẫn có quyền như cũ. Đường ghi (`write`: `annotate-docx`), tệp theo lần gửi/so sánh (`ApplicationAccess.Officer`, DOC-FILEVER-01) và quyết định kiểm tra (`Decide`, `allowReadOnly: false`) vẫn chỉ cán bộ thụ lý (hoặc được tham vấn cho `file-versions`). Đọc hồ sơ `DOCUMENTS_READY` vẫn đồng bộ trạng thái sẵn sàng và tạo QR như trước. Nguồn: DocumentForm `API/Security/ApplicationAccess.cs`, `API/Controllers/OfficerSubmissionsController.cs`, `Application/Services/ApplicationReadRules.cs`.
- **DOC-QR-07 — Trang xác minh khi QR không có PDF.** `GET /api/v1/public/applications/{id}/pdf-redirect`: có PDF → 302 như cũ; lỗi loại NotFound (không có PDF, mất blob PDF, không có QR) → trang HTML tiếng Việt (`text/html; charset=utf-8`, `noindex`): 200 "Mã QR hợp lệ" kèm mã tham chiếu (applicationId), thời điểm cấp mã theo giờ Việt Nam và lưu ý đối chiếu giấy tờ gốc, hoặc 404 "Không tìm thấy hồ sơ". Trang chỉ hiện dữ liệu đã có trong QR, không hiện họ tên/giấy tờ; chuỗi được mã hóa HTML. 400 (GUID rỗng) và 429 vẫn là JSON. Giữ nguyên giới hạn DOC-QR-06a/b. Nguồn: `API/Controllers/QrLookupController.PdfRedirect`, `Application/Services/QrVerificationPage.cs`.
- **DOC-FILE-MISSING-01 — Tệp mất khỏi kho lưu trữ.** Bản ghi giấy tờ/PDF còn nhưng blob không tải được → 404 `document.file_missing` "Tệp không còn trên hệ thống lưu trữ. Vui lòng tải lên lại (giấy tờ) hoặc tạo lại (bản PDF)." thay cho câu tiếng Anh. `document.supporting_document_not_found`/`generated_document_not_found` (không có bản ghi) đổi sang câu tiếng Việt, giữ mã. Giới hạn: danh sách `contents` vẫn dựa vào cờ `fileExists`; danh sách biểu mẫu vẫn hiện "Đã có tệp Word" theo DB dù tệp đã mất (sau sự cố blob 20/11/2026). Nguồn: `Domain/Errors/DocumentFormErrors.cs`, `DownloadSupportingDocumentQuery`, `DownloadGeneratedDocumentQuery`.
- **KB-STALE-01 — Tự tắt nguồn AI của thủ tục đã ẩn.** `KnowledgeStaleProcedureWorker` (AIOCR) chạy 1 phút sau khi khởi động rồi mỗi `Knowledge:StaleCheckMinutes` phút (mặc định 60, 0–1440; 0 = tắt), cần chuỗi kết nối `AiOcrDatabase`. Mỗi lượt: lấy danh sách thủ tục công khai; **chỉ khi danh sách đầy đủ** thì với mỗi nguồn PROCEDURE đang dùng mà không còn trong danh sách, hỏi lại Catalog thủ tục đó và chỉ tắt (`IsActive=false`) khi Catalog xác nhận không còn công khai. Không tạo/cập nhật nguồn, không bật lại, không gọi AI/embedding; nguồn PDF/TEXT/FAQ không bị đụng tới. Người thực hiện ghi Guid rỗng (hệ thống). Lỗi Catalog chỉ ghi log và thử lượt sau. "Đồng bộ tất cả" dùng chung logic. Nguồn: `Infrastructure/Knowledge/KnowledgeBaseService.DeactivateUnpublishedProcedures`/`StaleProcedureIds`, `KnowledgeStaleProcedureWorker.cs`, `API/AssistantRegistration.cs`.
- **IAM-USERNAME-01 — Tên đăng nhập đã chuẩn hóa.** Mọi đường tạo tài khoản (đăng ký công dân, Admin tạo Manager/Quản lý thủ tục, tạo cán bộ một cửa) đã cắt khoảng trắng và hạ chữ thường; đăng nhập cắt/hạ chữ đầu vào rồi so khớp chính xác. Tài khoản tạo bằng SQL tay có khoảng trắng/chữ hoa (vd. `"  test_mgr_a"`) không đăng nhập được bằng tên (vẫn được bằng email). Sửa dữ liệu bằng `docs/sql/iam-normalize-usernames.sql` (xem trước, bỏ qua bản bị trùng). Không đổi code IAM.
- **Không sửa trong đợt này:** L02 nút "Tiếp nhận tại quầy" (FE; API đã có); L09 nhật ký nghiệp vụ trống vì relay `Audit:RelayEnabled` mặc định tắt (AUDIT-SYSTEM-01, cần khóa ký + migration, việc vận hành); L10 chưa khai báo ngày lễ thật (dữ liệu, nhập qua UI Admin); lỗi 503 lần gọi đầu do `minReplicas: 0` (vận hành/chi phí).
- Lịch sử: 2026-11-25 (FIX-UIREVIEW-1125) thêm DISPATCH-DRAFT-01, DOC-READ-WARD-01, DOC-QR-07, DOC-FILE-MISSING-01, KB-STALE-01, IAM-USERNAME-01, NOTIFY-TEXT-01. Build 0/0, test 215/215; chưa deploy Workflow/DocumentForm/AIOCR/Analytics, chưa chạy SQL IAM.

## Sửa lỗi BE sau kiểm thử toàn hệ thống 27–28/11/2026 (FIX-FULLTEST-1128)

- **WF-CASE-02 — Tên trường hợp chụp vào hồ sơ (M-06).** Khi tạo hồ sơ, Workflow lưu `caseName` (tên trường hợp trong `contentPayload.cases` của thủ tục, cắt khoảng trắng, tối đa 500 ký tự) cạnh `caseCode`; cột `applications.case_name` nullable. Tên không đổi khi thủ tục đổi tên trường hợp hoặc bị ẩn. Hồ sơ tạo trước 28/11/2026 và thủ tục không đặt tên trường hợp có `caseName` = null — FE hiện `caseCode`. Không backfill hồ sơ cũ (Workflow không đọc DB Catalog). Nguồn: `WorkflowRequests.CaseNameOf`, `ApplicationRecord.CaseName`, migration `20261128030425_ApplicationCaseName`, `docs/sql/workflow-application-case-name.sql`.
- **DOC-QR-08 — Mã hồ sơ trên trang xác minh QR (L-33).** Bản ghi QR lưu `application_code` (HS-…, tối đa 64 ký tự) lấy từ Workflow lúc cấp QR; QR cấp trước 28/11/2026 được bổ sung ở lần kế tiếp người nộp/cán bộ mở hồ sơ đã sẵn sàng (không ghi đè mã đã có). Trang "Mã QR hợp lệ" có dòng "Mã hồ sơ"; chưa có mã thì ghi "Chưa có (tra theo mã tham chiếu bên dưới)". Trang vẫn không hiện họ tên/giấy tờ (DOC-QR-07). Nguồn: `ApprovedQr.SetApplicationCode`, `ApplicationAccess.EnsureQr`, `QrVerificationPage.Valid`, `docs/sql/documentform-qr-application-code.sql`.
- **DOC-ERR-VI-01 — Câu lỗi DocumentForm bằng tiếng Việt (M-03).** Mọi `detail` trong `DocumentFormErrors` là tiếng Việt; `code` giữ nguyên. `document.blob_upload_failed` không còn đưa thông báo lỗi kỹ thuật của kho lưu trữ ra ngoài (chỉ "Không lưu được tệp… thử lại sau"); `document.file_too_large` ghi dung lượng theo MB. Test `DocumentFormErrorTextTests` chặn câu tiếng Anh trong lớp này; các câu do validator truyền vào (`invalid_schema`, `invalid_docx_file`, `placeholder_mismatch`, `unsupported_file_type`) không nằm trong phạm vi kiểm.
- **ANA-08b — Tổng hợp trong ngày (M-11).** Ngoài lịch `Analytics:Cron` (mặc định 01:15, nhìn lại 7 ngày), job `analytics-intraday` tổng hợp lại riêng ngày hôm nay theo `Analytics:IntradayCron` (mặc định `10 7-18 * * *`, giờ Việt Nam); đặt chuỗi rỗng để tắt. Chỉ chạy khi `Analytics:JobsEnabled=true` và AnalyticsSystem đang có bản chạy (minReplicas 0 thì lịch bị lỡ).
- **ANA-10 — Chỉ số tiếp nhận tại quầy (M-11).** Hợp đồng ngày Workflow → Analytics có `officiallyReceivedCount` (số hồ sơ chuyển sang `OFFICIALLY_RECEIVED` trong ngày, đếm theo hồ sơ); `MetricTotals` trả `officiallyReceivedCount` ở overview, trends, procedures. Ngày đã tổng hợp trước khi deploy có giá trị 0 cho tới khi được tổng hợp lại (lookback 7 ngày tự làm; xa hơn cần IT_ADMIN rebuild). Cột `analytics.application_procedure_metrics."OfficiallyReceivedCount"`. Nguồn: `WorkflowAnalyticsSource.ReadDay`, `AnalyticsAggregationJob`, `docs/sql/analytics-officially-received-metric.sql`.
- **ANA-11 — Tên thủ tục trong thống kê (M-10).** `GET /api/v1/analytics/procedures` trả thêm `procedureTitle` cho từng dòng, lấy từ tên thủ tục chụp trong hồ sơ mới nhất của phường (Workflow, gồm cả thủ tục đã ẩn). Không có hồ sơ nào mang tên thì `procedureTitle` = null. Nguồn: `WorkflowAnalyticsSource.ReadDeadlines` (`procedures`), `AnalyticsService.ProcedureTitles`.
- **HEALTH-02 — Không báo sự cố khi dịch vụ đang khởi động (M-15).** Bộ thu sức khỏe (AnalyticsSystem) đo mỗi dịch vụ với thời gian chờ 5 giây; nếu hết giờ, không kết nối được hoặc nhận 502/503/504 thì đo lại một lần với `SystemHealth:RetryTimeoutSeconds` (mặc định 30, giới hạn 5–60). Chỉ kết quả lần đo lại được ghi; `responseTimeMs` là tổng hai lần. 500 và `status` Unhealthy thật không được đo lại. Nguồn: `SystemHealth.cs` (`HealthProbe`).
- **CAT-SORT-01 — Sắp xếp danh sách Quản lý thủ tục (M-12).** `GET /api/v1/procedure-manager/procedures?sortBy=Title` sắp thẳng theo tên, không còn đưa thủ tục cấp xã/phường lên trước (quy tắc ưu tiên cấp xã chỉ còn ở danh sách công khai `GET /api/v1/procedures`). Thứ tự chữ theo collation của cơ sở dữ liệu; tên bắt đầu bằng dấu ngoặc/ký hiệu vẫn đứng trước chữ cái. Chưa đổi collation (chưa kiểm được ICU `vi-VN` trên Azure). Nguồn: `ProcedureSearchOptions.PreferCommune`, `GetManagerProceduresPagedQuery`, `ProcedureRepository.Search`.
- **IAM-ROLE-DESC-01 — Mô tả vai trò tiếng Việt (L-30).** Seed 5 vai trò hệ thống có mô tả tiếng Việt. Migration `20261128030412_RoleDescriptionsVi` chỉ ghi khi mô tả đang trống hoặc vẫn là câu tiếng Anh cũ, không ghi đè mô tả Admin đã sửa. Nguồn: `IdentityConfigurations.cs`, `docs/sql/iam-role-descriptions-vi.sql`.
- **NOTIFY-TEXT-02 — Tiêu đề SUBMITTED cho công dân (L-11).** Thông báo trong ứng dụng: "Hồ sơ đã gửi tiền kiểm" (lần đầu), "Hồ sơ đã gửi lại tiền kiểm" (nộp lại); email nói rõ đây là gửi để cán bộ kiểm tra trước giấy tờ, chưa phải nộp hồ sơ hay tiếp nhận tại quầy. Thông báo đã tạo trước đó giữ nguyên. Nguồn: `NotificationInboxWorker.Create`, `NotificationEmailTemplate`.
- **M-05 (không sửa BE):** công dân và cán bộ đọc cùng `GET /api/v1/applications/{id}` (cùng `checklists`, `ForApplicant` chỉ ẩn lý do phân công) và cùng `GET /api/v1/applications/{id}/contents` (không lọc theo vai trò), nên lệch "1/2" và "2/2" ở hồ sơ 062 do FE tính khác nhau giữa hai màn. Kết luận theo code; chưa đọc dữ liệu thật của hồ sơ 062.
- Lịch sử: 2026-11-28 (FIX-FULLTEST-1128) thêm WF-CASE-02, DOC-QR-08, DOC-ERR-VI-01, ANA-08b, ANA-10, ANA-11, HEALTH-02, CAT-SORT-01, IAM-ROLE-DESC-01, NOTIFY-TEXT-02. Build 0/0, test 285/285; chưa chạy SQL, chưa deploy IAM/Catalog/Workflow/DocumentForm/Analytics.
- Lịch sử: 2026-12-01 (DOC-CONSULT-READ-01) mở quyền chỉ đọc cho `GET /api/v1/officer/submissions/{submissionId}/download-docx` qua `DOC-READ-WARD-01` và `CheckConsultationAccess` (giữ nguyên chặn ghi `annotate-docx` và `Decide`); Build 0/0, test 300/300; chưa deploy DocumentForm.
- Lịch sử: 2026-12-01 (PROD-RUNBOOK-1201) cập nhật `ChatService.NoSourceAnswer`, thêm `Gemini:TotalTimeoutSeconds` (85s) + log duration/error ở `GeminiAssistant`, fallback `Username` ở `UserDirectory.DisplayNameOf`, chuẩn hóa `ActorName` và script `docs/sql/workflow-calendar-closure-name-backfill.sql` ở `CalendarClosureService`; Build 0/0, test 307/307; chưa cấu hình SMTP IAM Azure, chưa sửa timeout `cccdExtract` bên FE, chưa deploy AIOCR/IAM/Workflow.

## Bật lại nguồn AI theo thủ tục (KB-REACTIVATE-1202, 02/12/2026)

- **KB-STALE-02 — Đồng bộ bật lại nguồn bị tắt vì thủ tục bị ẩn.** Bổ sung KB-STALE-01 (không đổi KB-STALE-01). Tài liệu tri thức lưu lý do ngừng dùng `inactive_reason`: `PROCEDURE_UNPUBLISHED` (đồng bộ hoặc tác vụ KB-STALE-01 tắt vì Catalog xác nhận thủ tục không còn công khai) hoặc `MANUAL` (Quản lý thủ tục tắt bằng `POST /documents/{id}/activation`); null khi đang dùng.
  - Khi Quản lý thủ tục bấm Đồng bộ (một thủ tục hoặc tất cả) và Catalog trả thủ tục đang công khai, nguồn loại PROCEDURE có lý do `PROCEDURE_UNPUBLISHED` được bật lại, kết quả `REACTIVATED`. Nội dung không đổi thì giữ nguyên chunk/embedding; nội dung đổi thì chia lại như đồng bộ thường (embedding chạy theo cơ chế sẵn có).
  - Nguồn `MANUAL` không bao giờ tự bật lại; chỉ bật bằng `/activation`.
  - Không có tác vụ nền tự bật lại hay tự đồng bộ nội dung (chủ dự án từ chối vì tốn hạn mức Gemini).
  - Dữ liệu cũ: migration `20261202011051_KnowledgeInactiveReason` gán `PROCEDURE_UNPUBLISHED` cho mọi nguồn PROCEDURE đang ngừng (trước đây không lưu lý do, nên nguồn tắt tay cũng được coi như vậy; Quản lý thủ tục tắt lại thì thành `MANUAL`) và `MANUAL` cho nguồn PDF/TEXT/FAQ đang ngừng.
  - Nguồn: `Domain/KnowledgeDocument.cs` (`KnowledgeInactiveReasons`), `Infrastructure/Knowledge/KnowledgeBaseService.SyncProcedure`/`SetActive`, `docs/sql/aiocr-knowledge-inactive-reason.sql`. Test `Aiocr/KnowledgeReactivationTests`.
- Lịch sử: 2026-12-02 (KB-REACTIVATE-1202) thêm KB-STALE-02. Build 0/0, test 300/300; chưa chạy SQL, chưa deploy AIOCR.

## Thời gian chờ AI (AI-TIMEOUT-1202, 02/12/2026)

- **AI-TIMEOUT-01 — Thứ tự ngưỡng chờ AI.** Áp dụng cho chat, đọc CCCD, kiểm tra giấy tờ và hỗ trợ cán bộ (`dossier-assist`), cùng đi qua `GeminiAssistant`. Ngưỡng bên trong phải nhỏ hơn ngưỡng bên ngoài để BE trả `504 ai.timeout` rõ ràng thay vì gateway/client tự cắt kết nối:

  | Lớp | Ngưỡng |
  |---|---|
  | deadline Gemini (`Gemini:TotalTimeoutSeconds`) | mặc định 150 giây; cấu hình được 10–155 giây, giá trị lớn hơn bị kẹp về 155 |
  | HttpClient gọi Gemini và `DossierSource` | 160 giây |
  | YARP cluster `ai-ocr` (`HttpRequest.ActivityTimeout`) | `00:02:50` (170 giây; trước đây mặc định YARP 100 giây) |
  | FE (web/mobile) | 180 giây |
  | Ingress Azure Container Apps | ~240 giây, không sửa |

  - Tăng thêm phải giữ đúng thứ tự trên.
  - `dossier-assist` còn đọc hồ sơ trước khi gọi Gemini nên tổng thời gian có thể sát 170 giây.
  - Nguồn: `GeminiAssistant.cs` (`DefaultTotalTimeoutSeconds`, `TotalTimeoutSeconds`), `API/AssistantRegistration.cs`, `src/Gateways/WardMate.YarpGateway/appsettings*.json`. Test `Aiocr/AiTimeoutTests`.
- Lịch sử: 2026-12-02 (AI-TIMEOUT-1202) thêm AI-TIMEOUT-01; sửa câu deadline 85 giây trong CHAT-QUALITY-01. Build 0/0, test 319/319; chưa deploy AIOCR, Gateway.

## Chống tạo trùng bản PDF sau tiền kiểm (DOC-PDF-DEDUP-01, 05/12/2026)

- **DOC-PDF-DEDUP-01 — Tái sử dụng bản PDF còn hợp lệ và khóa song song.** Trong `GeneratePdfDocumentCommandHandler` (`POST /api/v1/applications/{applicationId}/generate-pdf`), giữ mã trả về **HTTP 200** và `GeneratedDocumentDto`. Sau khi kiểm tra quyền, sở hữu và trạng thái `ReadyForDownload`:
  - Khóa tuần tự theo `(submissionId, documentType)` qua `IDocumentDbContext.AcquirePdfGenerationLockAsync`: dùng `pg_advisory_xact_lock(hashtextextended(..., 401))` trong transaction trên PostgreSQL (an toàn khi chạy nhiều replica) và `SemaphoreSlim` theo khóa trên môi trường non-relational/InMemory.
  - Nâng cấp mã QR cũ (`/qr-lookup` → `/pdf-redirect`) hoặc tạo QR nếu chưa có **trước** bước kiểm tra PDF sẵn có.
  - Tính `reviewedAt = submission.ReviewedAt ?? submission.UpdatedAtUtc ?? submission.CreatedAtUtc`. Nếu đã có bản `GeneratedDocument` cùng `(ApplicationId, SubmissionId, DocumentType)` chưa xóa (`!IsDeleted`) với `CreatedAtUtc >= reviewedAt` và file trên Blob còn tồn tại (`ExistsAsync == true`), trả về ngay bản đó mà không tải DOCX, không gọi Gotenberg, không upload Blob và không thêm dòng DB.
  - Nếu bản DB cũ trỏ tới Blob đã mất (`ExistsAsync == false`), soft-delete bản lỗi rồi render lại bản mới. Nếu cán bộ yêu cầu sửa rồi xác nhận sẵn sàng lại (`ReviewedAt` mới hơn), tạo bản PDF mới bình thường.
  - Dọn dữ liệu trùng cũ: `docs/sql/documentform-dedup-generated-documents.sql` (idempotent, soft-delete các dòng trùng `(submission_id, document_type)` giữ lại bản `created_at` mới nhất; không đụng dòng `submission_id IS NULL` như `COMBINED_APPLICATION`).
  - Giới hạn: nếu xóa nhầm trên DB mà chưa xóa file Blob tương ứng thì file Blob cũ vẫn tồn tại trên storage. Test: `DocumentForm/GeneratePdfDeduplicationTests`.
- Lịch sử: 2026-12-05 (DOC-PDF-DEDUP-01) thêm DOC-PDF-DEDUP-01 và SQL `docs/sql/documentform-dedup-generated-documents.sql`. Build 0/0, test 325/325 (unit level với EF InMemory & fake Blob/Gotenberg); chưa chạy SQL trên Azure, chưa deploy DocumentForm.

## Quyền thụ lý sau điều phối và header `no-store` (REVIEW-TRANSFER-1208, 08/12/2026)

- **REVIEW-TRANSFER-01 — Cách ly quyền ghi sau chuyển hồ sơ FD1 → FD2 và chống cache chi tiết:**
  - `GET /api/v1/officer/applications/{id}` (cùng `pending`, danh sách `/officer/applications`, `comments`, `versions`, `diff`, `ApplicationsController.List`/`Get` và `OfficerSubmissionsController.GetSubmissionsByApplication`/`DownloadDocx`) trả header `Cache-Control: no-store`. `YarpGateway` không bật OutputCache/ResponseCaching nên chuyển tiếp nguyên header.
  - `ApplicationReviewStore.Mutate` khóa dòng `applications` (`SELECT ... FOR UPDATE`), nên sau khi `DispatchService.Assign` (`TRANSFER`) commit, phiên FD1 cũ gọi `comments`, `comments/{id}/withdraw`, `request-revision`, `confirm-readiness`, `officially-received` đều bị chặn **`403 application.forbidden`** (chuẩn hóa cả pre-check ở `OfficerApplicationController.ConfirmReadiness` thành ProblemDetails JSON thay vì 403 rỗng), không phát Outbox/thông báo cho công dân, giữ nguyên nhận xét cũ của FD1 cho FD2 xử lý tiếp.
  - Trên `DocumentForm` (`OfficerSubmissionsController`, `ApplicationAccess`): các đường ghi (`request-revision`, `confirm-readiness`, `annotate-docx`) yêu cầu `FRONT_DESK_OFFICER` không kiêm `MANAGER` và trả ProblemDetails `403 document.application_forbidden` (kể cả khi `Decide` gặp `403` từ Workflow do chạy đồng thời). `SaveOfficerAnnotatedDocxCommandHandler` hỗ trợ callback kiểm tra lại quyền thụ lý (`VerifyWriteAccess`) ngay trước `SaveChangesAsync`, xóa blob vừa upload nếu mất quyền giữa chừng. Lưu ý giới hạn: giữa hai service dùng DB riêng (`DocumentForm` và `ApplicationWorkflow`) không có khóa giao dịch chéo DB; cửa sổ kiểm tra được thu hẹp về bước ghi DB cuối.
  - Nguồn: `ApplicationWorkflow.API/Controllers/ApplicationReviewController.cs`, `ApplicationsController.cs`, `DocumentForm.API/Controllers/OfficerSubmissionsController.cs`, `Security/ApplicationAccess.cs`, `DocumentForm.Application/Commands/SaveOfficerAnnotatedDocxCommand.cs`. Test: `Workflow/OfficerTransferAccessTests`, `DocumentForm/OfficerAnnotateTransferTests`.
- Lịch sử: 2026-12-09 (`LEAVE-SHIFT-SCHEDULE-1209`) thêm `WF-WS-11` (bắt buộc từng ngày `UTC+07:00` trong `POST /api/v1/staffing/leaves` và `leave-drafts` `Create`/`Edit`/`Submit` phải có ca làm còn hiệu lực giao với khung giờ xin nghỉ).

## Lịch nghỉ lễ cả năm & quyền đọc cho Công dân (`CALENDAR-YEARLY-01`, 10/12/2026)

- **CALENDAR-YEARLY-01 — Đồng bộ và tra cứu lịch nghỉ toàn quốc theo năm dương lịch:**
  - `VietnamHolidayCalendar.Generate(year, includeSubstituteDays, nationalDayAdjacentBefore)` tính tự động lịch nghỉ chuẩn Việt Nam cho năm `2000..2100` (`01/01`, 5 ngày Tết Nguyên Đán và Giỗ Tổ `10/03 Âm lịch` qua `ChineseLunisolarCalendar` chuẩn UTC+07, `30/04`, `01/05`, `02/09` + ngày liền kề, kèm ngày nghỉ bù khi lễ rơi vào Thứ Bảy/Chủ Nhật).
  - `POST /api/v1/staffing/closures/national/yearly` (`IT_ADMIN`, `workflow.calendar.manage`): chỉ cho đồng bộ năm hiện tại hoặc năm kế tiếp (`today.Year .. today.Year + 1`), giới hạn tối đa 100 dòng `overrides`, khóa `CalendarLocks.Write` một lần. **Không ghi đè hoặc xóa ngày nghỉ đang hiệu lực đã tồn tại** (bao gồm ngày do Admin thêm tay qua `POST /closures/national`), bỏ qua ngày quá khứ (`< today`), chỉ chèn các ngày tương lai còn thiếu và gọi `Reschedule(...)` 1 lượt duy nhất cho toàn bộ hồ sơ `KNOWN`.
  - `GET /api/v1/staffing/closures/yearly?year=...&wardCode=...`: mở cho `IT_ADMIN`, `MANAGER`, `FRONT_DESK_OFFICER` **và `REGISTERED_CITIZEN`** (policy `workflow.calendar.yearly.read`). Công dân luôn chỉ nhận các ngày nghỉ đang hiệu lực (`CancelledAtUtc == null`): mặc định trả ngày nghỉ quốc gia (`WardCode == null`), và gộp thêm ngày nghỉ phường tương ứng nếu truyền `?wardCode=...`.
  - Giới hạn: dùng `ChineseLunisolarCalendar` làm chuẩn lịch âm nội bộ; trường hợp hiếm lệch lịch âm hoặc hoán đổi ngày nghỉ đặc thù theo công văn Chính phủ hằng năm, Admin truyền `overrides` lúc sync hoặc bổ sung/hủy bằng `POST /closures/national` và `POST /closures/{id}/cancel`.
  - Nguồn: `Application/VietnamHolidayCalendar.cs`, `Application/CalendarContracts.cs`, `Infrastructure/CalendarClosureService.cs`, `API/Controllers/CalendarClosuresController.cs`, `API/WorkflowSecurity.cs`. Test: `Workflow/CalendarYearlyClosureTests`.

## AI hỗ trợ người dân rà soát hồ sơ (AI-CITIZEN-1211, 11/12/2026)

- **AI-CITIZEN-PRECHECK-01 — Người dân tự nhờ AI hỗ trợ rà soát hồ sơ.** `POST /api/v1/ai-ocr/applications/{id}/citizen-assist`.
  - Quyền: đọc hồ sơ bằng token của người gọi qua Workflow `GET /api/v1/applications/{id}` (chỉ trả cho chủ hồ sơ) và kiểm thêm `userId == sub`, sai → 403 `ai.not_application_owner`. Tệp đọc qua `contents`, `citizen/submissions/{id}/download-docx?applicantId=`, `supporting-documents/{id}/download`; DocumentForm kiểm quyền lại ở từng lượt. Không dùng endpoint `officer/...`, không service key.
  - Trạng thái: chỉ `DRAFT`, `NEED_REVISION`; khác → 409 `ai.application_not_editable`.
  - Giới hạn tệp như AI-OFFICER-ASSIST-01 (8 tệp, 5 ảnh/PDF, 12 MiB, 60.000 ký tự, 8 MiB/tệp). Không có tệp phân tích được → 422 `ai.dossier_empty`.
  - Lời nhắc riêng cho người dân: chỉ nêu điểm nên xem lại; không kết luận hợp lệ/đạt/được duyệt/được tiếp nhận; không đánh giá thật giả, danh tính; tệp là dữ liệu không tin cậy.
  - Hậu kiểm của BE: thêm mục bắt buộc chưa có tệp vào `missingRequired`; không để `NO_POINTS_FOUND` khi còn mục thiếu, `MISMATCH` hoặc điểm `SHOULD_REVIEW`; che dãy ≥ 9 chữ số (giữ 4 đầu, 3 cuối) trong mọi chữ trả về; điểm gắn mục theo tên mục (không phân biệt hoa thường), không khớp thì vào `generalPoints`.
  - Kết quả luôn có `disclaimer`; không có trường `isValid`. AI không sửa hồ sơ, không đổi trạng thái, không chặn gửi.
  - Giới hạn: AI có thể nêu sai hoặc bỏ sót; BE chỉ kiểm cấu trúc JSON, không kiểm chứng nội dung. Chưa chạy với Gemini thật. Nguồn: `AssistantController.CitizenAssist`, `DossierSource.LoadForCitizen`, `GeminiAssistant.ReviewForCitizen/ParseCitizenReview/CitizenInstruction`, `Application/CitizenAssistContracts.cs`.
- **AI-VERIFY-02 — Kiểm từng giấy tờ: ngôn ngữ hỗ trợ, DOCX, giới hạn trạng thái.** `POST /api/v1/ai-ocr/documents/verify`.
  - DOCX được trích chữ (`DocxText`) gửi cho AI; DOCX không có chữ → 422 `ai.docx_empty`. PDF/PNG/JPEG/WebP/HEIC như cũ; định dạng khác → 415 `ai.unsupported_file`.
  - Prompt gửi thêm yêu cầu kèm theo của mục checklist (bản chính/bản sao, số lượng, điều kiện, ghi chú) lấy từ snapshot checklist của hồ sơ.
  - Mô hình phải trả `howToFix`; thiếu → 502 `ai.invalid_response`. `isValid=true` bị hạ về `false` khi có `qualityIssues`, độ tin cậy < 0,7 hoặc không nhận ra loại giấy tờ (thêm câu "AI chưa đủ chắc chắn, nên tự xem lại tệp này."). Response luôn có `disclaimer`.
  - Chủ hồ sơ (Workflow trả hồ sơ qua đường của người dân) chỉ dùng khi `DRAFT`/`NEED_REVISION`, khác → 409 `ai.application_not_editable`. Cán bộ (đi qua `officer/applications`) không bị giới hạn này.
  - Nguồn: `AuthorizedDocumentSource.Download`, `GeminiAssistant.Verify/VerifyParts/ParseVerification/VerifyInstruction`.
- **AI-CACHE-01 — Giữ kết quả AI hỗ trợ trong bộ nhớ.** `AssistResultCache` (singleton, tối đa 2.000 mục, 24 giờ, không ghi DB, mất khi replica khởi động lại hoặc khi chạy nhiều replica thì mỗi replica giữ riêng).
  - `verify`: khóa = id giấy tờ + mục + băm(loại giấy tờ, yêu cầu) + SHA-256 nội dung tệp.
  - `citizen-assist`: khóa = id hồ sơ + băm(trạng thái, lựa chọn, tên thủ tục, danh mục, từng tệp gồm id/mục/tên/lý do bỏ qua/SHA-256 nội dung).
  - Quyền và trạng thái luôn được kiểm (tải tệp) trước khi tra cache; trúng cache → `cached=true`, không gọi Gemini, không tính lượt. Bộ nhớ có chứa kết quả có thông tin cá nhân (đã che số dài) trong tối đa 24 giờ.
- **AI-QUOTA-SPLIT-01 — Hạn mức riêng cho rà soát hồ sơ của người dân.** `CITIZEN_ASSIST` thuộc `AiOperations.Limited` (tính vào `Assistant:DailyRequestsTotal`) và `AiOperations.SeparateQuota`: đếm riêng theo người với `Assistant:DailyCitizenAssistPerUser` (mặc định 3, 0–1000, 0 = không giới hạn riêng), vượt → 429 `ai.feature_quota_exceeded`. Lượt chung `Assistant:DailyRequestsPerUser` không đếm các thao tác có hạn mức riêng. Đếm không khóa: gọi đồng thời sát ngưỡng có thể vượt vài lượt (như AI-USAGE-01). Nguồn: `AiUsageService.Admit/OwnLimit`.
- Lịch sử: 2026-12-11 (AI-CITIZEN-1211) thêm AI-CITIZEN-PRECHECK-01, AI-VERIFY-02, AI-CACHE-01, AI-QUOTA-SPLIT-01. Build 0/0, test 354/354 (unit, HTTP giả, không gọi Gemini); chưa deploy AIOCR.
- **AI-FORM-LINE-01 — AI hỗ trợ điền một dòng tờ khai.** `POST /api/v1/ai-ocr/form-lines/assist` (AI-CITIZEN-1211, Giai đoạn B).
  - Đầu vào (`FormLineAssist.Validate`): ba id khác rỗng; `lineText` 1–500 ký tự sau cắt khoảng trắng; `lineKey` rỗng hoặc 1–16 ký tự hex; `question` null hoặc ≤ 1000; `conversation` ≤ 6 lượt, role `user`/`assistant`, nội dung 1–1000 (user) / 1–3000 (assistant); có `conversation` thì phải có `question`. Sai → 400 `ai.invalid_input`. Request ≤ 96 KiB.
  - Quyền (`FormLineSource`): Workflow `GET /api/v1/applications/{id}` bằng token người dân, `userId == sub` (403 `ai.not_application_owner`), trạng thái `DRAFT`/`NEED_REVISION` (409 `ai.application_not_editable`), mục thuộc hồ sơ (404 `ai.checklist_not_found`), `templateId` là `formTemplateId` của mục hoặc của một phần tử `forms` (404 `ai.template_not_in_checklist`). Phôi mẫu tải qua API công khai của DocumentForm, chỉ mẫu đang hoạt động (404 `ai.template_not_found`), ≤ 8 MiB.
  - Tách dòng (`FormTemplateLines`): mỗi đoạn có chữ trong thân tài liệu (kể cả trong bảng), tối đa 3.000 dòng, mỗi dòng ≤ 1.000 ký tự. Khớp: `paraId` duy nhất (không phân biệt hoa thường) → chữ chuẩn hóa trùng nguyên dòng → nhãn trước `:` → dòng mẫu dài nhất là tiền tố. Chuẩn hóa bỏ chuỗi dấu chấm/gạch/… điền chỗ trống, gộp khoảng trắng, chữ thường. Không đọc được mẫu → 422 `ai.template_unreadable`.
  - Dữ liệu gửi AI: tên thủ tục, trường hợp, mục, tên mẫu, tiêu đề phần gần nhất, ≤ 3 dòng mẫu trước/sau, dòng mẫu gốc (khi khớp) hoặc `lineText` (khi không khớp, đánh dấu không tin cậy), lượt hỏi trước, câu hỏi, nguồn kiến thức. Không gửi phần người dân đã điền ở dòng khác.
  - Nguồn: chỉ khi `Knowledge:RagEnabled`; giữ nguồn của đúng thủ tục và nguồn không gắn thủ tục, bỏ nguồn của thủ tục khác, tối đa 5. Trích dẫn tính theo dấu `[n]` trong mọi trường chữ của câu trả lời (`ChatService.Cite`); không có dấu → `grounded = false`.
  - Kiểm JSON (`ParseFormLine`): `answer` 1–2000; các mảng ≤ 8 phần tử, mỗi phần tử ≤ 500; `example`, `askOfficerWhen` ≤ 500 (rỗng → null); `suggestedQuestions` làm sạch còn ≤ 3, mỗi câu ≤ 150, bỏ trùng. Sai → 502 `ai.invalid_response`.
  - Cache (AI-CACHE-01): chỉ lần bấm đầu (`question = null`) của dòng **đã khớp mẫu**, khóa = mẫu + SHA-256 tệp mẫu + chỉ số dòng + thủ tục + trường hợp + trạng thái RAG, giữ 7 ngày, dùng chung mọi người dân (không chứa dữ liệu cá nhân). Hỏi tiếp và dòng không khớp không cache.
  - Không lưu câu hỏi, lượt hỏi, `lineText` vào DB/log (chỉ một dòng `ai_request_logs` không có nội dung). AI không ghi vào tờ khai.
  - Hạn mức (AI-QUOTA-SPLIT-01): `FORM_LINE_ASSIST` có hạn mức riêng `Assistant:DailyFormLineAssistPerUser` (mặc định 20, 0–1000), vượt → 429 `ai.feature_quota_exceeded`.
  - Giới hạn: khớp theo chữ có thể chọn sai dòng khi mẫu có nhiều dòng giống nhau; nội dung hướng dẫn do AI tạo, BE không kiểm chứng; chưa chạy với Gemini thật. Nguồn: `FormLineAssistService`, `FormLineSource`, `FormTemplateLines`, `GeminiAssistant.AssistLine/FormLineContents/ParseFormLine/FormLineInstruction`, `Application/FormLineAssistContracts.cs`.
- Lịch sử: 2026-12-11 (AI-CITIZEN-1211, Giai đoạn B) thêm AI-FORM-LINE-01; AI-QUOTA-SPLIT-01 thêm `FORM_LINE_ASSIST`. Build 0/0, test 373/373; chưa deploy AIOCR.
- **AI-DOSSIER-GUARD-01 — Kiểm tra cứng tệp trùng tờ khai sau AI.** `DossierGuard.FormCopies/Apply` (Application) áp dụng cho `dossier-assist` (controller, sau `Review`) và `citizen-assist` (`CitizenAssist.Build`, trước khi lưu cache).
  - Điều kiện: tệp không phải `SUBMISSION`, đã phân tích, có chữ DOCX, gắn vào mục **không** có mẫu (`formTemplateId` rỗng và `forms[]` rỗng); và có một `SUBMISSION` DOCX của cùng hồ sơ cùng số hiệu "Mẫu số NN/XX" hoặc trùng ≥ 80% nhãn dòng (nhãn = phần trước `:`, bỏ dấu chấm/gạch điền chỗ trống, chữ thường; cần ≥ 5 nhãn ở tệp ít nhãn hơn).
  - Hệ quả cán bộ: thêm issue sai loại; bỏ `crossChecks`/`extractedFields` có nguồn chứa tên tệp đó; `overallAssessment = NEEDS_ATTENTION`. Người dân: điểm `SHOULD_REVIEW` ở mục đó; bỏ `crossChecks` lấy từ tệp đó; `NO_POINTS_FOUND` → `HAS_POINTS_TO_REVIEW`.
  - `missingItems`/`missingRequired` trùng tên (hoặc chứa tên, tên ≥ 6 ký tự) một mục đã có tệp được phân tích → chuyển thành "đã có tệp nhưng không thấy đúng loại", không còn là "thiếu".
  - Giới hạn: không phát hiện ảnh/PDF sai loại (do AI); không phát hiện tờ khai trùng khi hồ sơ không có `SUBMISSION` DOCX hoặc người gọi bỏ tờ khai (`includeSubmissions=false`).
- **AI-REVIEW-STABLE-01 — Ổn định kết quả rà soát.** `GeminiAssistant.ModelFor/TemperatureFor`: thao tác `DOSSIER_ASSIST`, `CITIZEN_ASSIST`, `DOCUMENT_VERIFY` gửi `temperature` = `Gemini:ReviewTemperature` (mặc định 0.2, kẹp ≤ 2, âm = không gửi) và dùng `Gemini:ReviewModel` khi có (rỗng → `Gemini:Model`, cùng kiểm tên model). Thao tác khác không gửi `temperature`. Kết quả trả `model` thực dùng. Giới hạn: Gemini không bảo đảm cùng kết quả kể cả nhiệt độ thấp.
- **AI-OFFICER-ASSIST-01 (cập nhật 11/12/2026):** prompt cán bộ kiểm loại giấy tờ từng tệp, chỉ trích thông tin từ tờ khai, không đối chiếu tờ khai với tờ khai; danh mục gửi AI có yêu cầu bản chính/bản sao và nhãn "tờ khai theo mẫu"/"giấy tờ" (`DossierChecklistItem.IsFormItem` đọc từ `formTemplateId`/`forms[]` của Workflow).
- Lịch sử: 2026-12-11 (AI-DOSSIER-FIX-1211) thêm AI-DOSSIER-GUARD-01, AI-REVIEW-STABLE-01; cập nhật AI-OFFICER-ASSIST-01. Build 0/0, test 393/393; chưa deploy.
- **SYS-SETTINGS-01 — IT_ADMIN sửa các con số hệ thống khi đang chạy.** Danh mục `SettingCatalog` (`src/BuildingBlocks/WardMate.RuntimeSettings`), lưu ở bảng `system_settings` của AnalyticsSystem (không migration mới).
  - Quyền: chỉ `IT_ADMIN` (`AnalyticsAccess("IT_ADMIN")`), cần `SystemAdministration:Enabled`. Khóa ngoài danh mục → 404 `system.setting_not_found`.
  - Kiểm giá trị: số nguyên trong `[Min, Max]` của khóa; giờ bắt đầu < giờ kết thúc làm việc; lý do 3–500 ký tự; `expectedVersion` khớp (409 khi lệch). Khôi phục mặc định xóa dòng đã đặt, ghi nhật ký `system.setting.reset`.
  - Thứ tự giá trị ở mỗi dịch vụ (`RuntimeSettingsStore.Get`): giá trị Admin đặt → khóa cấu hình cũ (`LegacyKey`, ví dụ `Assistant:DailyCitizenAssistPerUser`, `Knowledge:MinScore`×100) → mặc định danh mục; luôn kẹp trong `[Min, Max]`.
  - Phân phối: AIOCR, ApplicationWorkflow, DocumentForm, IAM đọc `GET /internal/v1/system/settings` của AnalyticsSystem mỗi `RuntimeSettings:RefreshSeconds` (mặc định 30, kẹp 5–3600) với `X-Analytics-Key`; AnalyticsSystem đọc thẳng DB. Thiếu `RuntimeSettings:BaseUrl` hoặc `Analytics:ServiceKey` → dịch vụ chỉ dùng cấu hình cũ/mặc định. Lỗi mạng giữ giá trị lần đọc trước; khởi động lại thì dùng cấu hình cũ cho tới lần đọc đầu.
  - Hạn tiền kiểm (`ReviewDeadlineSettings.Effective`): giá trị mới chỉ vào hồ sơ gửi tiền kiểm sau lúc sửa (chính sách được chụp vào `DeadlinePolicySnapshot`); hồ sơ đang chạy không tính lại. Ngày lễ vẫn lấy từ cấu hình `ReviewDeadline:Holidays`. Bộ giá trị không hợp lệ → giữ chính sách cấu hình. Đây là thay đổi có chủ đích theo yêu cầu chủ dự án 12/12/2026; mặc định vẫn 45 giờ làm việc, 07:30–16:30, Thứ Hai–Thứ Sáu.
  - Giới hạn theo phút (khách chat AI, đăng nhập theo IP, mẫu/QR công khai): giá trị nằm trong khóa phân vùng của rate limiter nên đổi có hiệu lực ngay; cửa sổ đang chạy với giá trị cũ hết sau tối đa 1 phút.
  - Dung lượng tệp: trần cứng 20 MB (`UploadLimits.HardMaxBytes`, `KnowledgePdfReader.MaxBytes`, `LeaveDraftService.MaxBytes`, `AvatarRules.MaxUploadBytes`); giới hạn request tăng tương ứng (ảnh đại diện, PDF kiến thức, tệp đơn nghỉ lên 20 MB + phần đệm), giới hạn thực tế kiểm theo khóa.
  - Không thuộc danh mục: độ dài cột DB, giới hạn kỹ thuật Gemini, chuỗi timeout AI-TIMEOUT-01, ca trực (ngoài phạm vi chủ dự án chọn).
  - Giới hạn: màn Admin hiển thị mặc định danh mục cho khóa chưa đặt của dịch vụ khác, có thể khác biến môi trường cũ của dịch vụ đó. Bộ đếm đăng nhập sai vẫn theo từng replica.
- Lịch sử: 2026-12-12 (SYS-SETTINGS-1212) thêm SYS-SETTINGS-01; mở rộng `/api/v1/system/settings` từ 1 khóa lên toàn danh mục. Build 0/0, test 399/399; chưa deploy.

## Thông báo ngày nghỉ khi đăng nhập & Hạn mức ngày nghỉ phép 2 cấp (`LEAVE-QUOTA-1211`, 11/12/2026)

- **HOLIDAY-LOGIN-01 — Thông báo ngày nghỉ lễ cho Manager & Cán bộ một cửa khi đăng nhập:**
  - `GET /api/v1/staffing/closures/today?notifyInApp=true` (`workflow.staffing.read`: `MANAGER`, `FRONT_DESK_OFFICER`): kiểm tra ngày hôm nay (`UTC+07:00`) có `CalendarClosure` đang hiệu lực (quốc gia hoặc đúng `WardCode` của người gọi). Khi là ngày nghỉ và `notifyInApp=true`, hệ thống kiểm tra bảng `holiday_login_notices` (unique theo `(user_id, notice_date)`) dưới khóa phường; chỉ ghi Outbox sự kiện `STAFFING` (`Status="HOLIDAY_TODAY"`, `OfficerId=actor.Id`, `NotifyManagers=actor.CanManageWard`) đúng **1 lần/ngày/người** để `AnalyticsSystem` (`WorkflowNotificationConsumer`, `NotificationInboxWorker`) tạo thông báo In-App + SignalR cho đúng cá nhân đó. Nguồn: `HolidayLoginNotice`, `CalendarClosureService.GetToday`, `WorkflowNotificationConsumer`, `NotificationInboxWorker`.
- **LEAVE-QUOTA-01 — Hạn mức ngày nghỉ theo tháng/năm 2 cấp (IT Admin → Manager) và kiểm tra ngay lúc gửi:**
  - Bảng `leave_allowance_policies`: giá trị `MaxMonthlyDays` (`0..31`), `MaxYearlyDays` (`>= MaxMonthlyDays`, `0..366`), bội số `0.5`, lưu theo từng `Year`.
  - `IT_ADMIN` (`workflow.calendar.manage`) đặt/xem trần toàn hệ thống qua `GET/PUT /api/v1/staffing/leave-quotas/global`. `MANAGER` (`workflow.staffing.manage`) đặt/xem cho phường mình qua `GET/PUT /api/v1/staffing/leave-quotas/ward`; yêu cầu IT Admin phải đặt trần năm đó trước (`409 staffing.global_quota_required`) và mức phường không được vượt trần IT Admin (`400 staffing.quota_exceeded_admin_limit`). Hạn mức hiệu lực luôn là `min(ward, global)` (giữ trần tối thượng nếu Admin hạ trần sau đó).
  - Cán bộ/Manager xem số dư qua `GET /api/v1/staffing/leave-quotas/my`.
  - Khi cán bộ gửi đơn (`POST /leaves`, `leave-drafts` `Create`/`Edit`/`Submit`, `POST /shift-change-requests`), `LeaveQuotaService.ValidateAgainstQuotaAsync` cộng **cả `APPROVED` lẫn `PENDING`** (gồm `OfficerLeaves` và `ShiftChangeRequests` đang chờ) theo quy tắc `0.5`/`1.0` ngày (nếu ngày có 2 ca và nghỉ 1 ca tính `0.5`, nếu chỉ có 1 ca hoặc nghỉ hết ca tính `1.0`) và chặn ngay với `400` nếu vượt tháng hoặc năm; tái kiểm tra với `APPROVED` khi Manager duyệt (`DecideLeave`, `DecideChange` → `409`). Lưu ý: nếu chưa cấu hình hạn mức cho năm nào thì không chặn quota năm đó. SQL: `docs/sql/workflow-leave-quotas-and-holiday-notices.sql`. Test: `Workflow/LeaveQuotaAndHolidayNoticeTests`.

- **AI-USAGE-STATS-01 — Số liệu sử dụng AI phân biệt lượt và người.** `AiUsageStats.Summarize` (`src/Services/WardMate.Services.AIOCR/WardMate.Services.AIOCR.Application/AiUsageStats.cs`), gọi từ `AiUsageService.Report`.
  - Nguồn: bảng `ai_request_logs` của AIOCR; kỳ `[from 00:00, to+1 00:00)` giờ UTC+07, tối đa 93 ngày (giữ `ai.invalid_range`).
  - Chỉ tính thao tác trong `AiOperations.Limited`; `totalRequests` = SUCCESS + FAILED; `rejected` tách riêng; `uniqueUsers` = số `UserId` khác null khác nhau trong các dòng không bị từ chối.
  - Giới hạn: khách không có định danh (không lưu IP) → chỉ đếm lượt; dòng ghi log lỗi (best effort) thì không được đếm; tải tối đa ~93 ngày × trần lượt/ngày dòng 4 cột vào bộ nhớ.
- Lịch sử: 2026-12-13 (AI-USAGE-STATS-1213) thêm AI-USAGE-STATS-01, khối `summary` cho `/api/v1/ai/knowledge/usage`. Build 0/0, test 404/404; chưa deploy.
- **AI-REVIEW-COMMENT-01 — Nhận xét từ gợi ý AI.** `DossierFindings.Build` (`src/Services/WardMate.Services.AIOCR/WardMate.Services.AIOCR.Application/DossierFindings.cs`) gắn phát hiện vào mục checklist chỉ khi tên khớp mục thật (so chuẩn hóa, hoặc câu chứa tên mục ≥ 6 ký tự, chọn tên dài nhất); không khớp → không gắn. Tối đa 50 phát hiện.
  - Workflow: `ApplicationComment.Source` ∈ {`OFFICER`, `AI_SUGGESTION`} (check constraint `ck_application_comments_source`, mặc định `OFFICER`). Batch `POST .../comments/batch` 1–20 mục, kiểm hết trước khi thêm (không thêm dở dang); cùng quyền và trạng thái như thêm một nhận xét (cán bộ đang thụ lý, `UNDER_REVIEW`, đúng phiên bản). AI không bao giờ tự tạo nhận xét.
- **DEADLINE-OUTCOME-01 — Kết quả hạn từng hồ sơ.** `DeadlineOutcomes.Of` (`.../ApplicationWorkflow.Domain/ReviewDeadline.cs`) tính từ `DeadlineStatus`, `DueAtUtc`, `DocumentsReadyAt`, `DeadlinePausedAtUtc`, `Status`; bộ lọc `ApplicationReviewStore.ByOutcome` dùng cùng quy tắc. `LATE` = sẵn sàng sau hạn, giữ nguyên sau khi trạng thái đổi.
  - Hạn không đổi sau khi sẵn sàng (lịch đóng cửa chỉ tính lại hồ sơ chưa sẵn sàng), nên kết quả ổn định.
  - Xác nhận sẵn sàng sau hạn: ghi câu trễ hạn vào lịch sử và sự kiện `COMPLETED_LATE`; không chặn thao tác. `lateWorkingMinutes` theo lịch chụp trong hồ sơ, không trừ ngày đóng cửa của phường (có thể lớn hơn thực tế khi có ngày đóng cửa).
  - Giới hạn: hồ sơ cũ không có câu trễ trong lịch sử (không viết lại lịch sử); `UNKNOWN` giữ nguyên cho dữ liệu thiếu căn cứ.
- Lịch sử: 2026-12-13 (REVIEW-AI-DEADLINE-1213) thêm AI-REVIEW-COMMENT-01, DEADLINE-OUTCOME-01; migration Workflow `CommentSource`. Build 0/0, test 412/412; chưa deploy.
- **SYS-SETTINGS-01 (sửa 2026-12-16, SYS-SETTINGS-FIX-1216):** ràng buộc DB `ck_system_setting_value` đổi từ `1–366` thành `-1–1000000` (migration `20261216022637_SystemSettingValueRange`). Trước đó mọi giá trị hợp lệ theo danh mục nhưng ngoài 1–366 bị PostgreSQL từ chối (SqlState 23514) → 500. Khoảng từng khóa vẫn kiểm ở `SettingCatalog.Validate`; test `SystemSettingStorageTests` kiểm Min/Max/Default mọi khóa nằm trong ràng buộc DB (kiểm trên model EF, không chạy PostgreSQL thật). `RuntimeSettingsPoller` ghi cảnh báo khi đọc lỗi (một lần cho mỗi đợt lỗi).
- Lịch sử: 2026-12-16 (SYS-SETTINGS-FIX-1216) sửa ràng buộc giá trị cấu hình; build 0/0, test 414/414; chưa deploy.

## Xếp lịch làm việc hàng loạt theo tháng (`BULK-SCHEDULE-1214`, 14/12/2026)

- **WF-WS-12 — Tự động điền ca làm việc theo tháng cho tập cán bộ được chọn:**
  - `POST /api/v1/staffing/schedules/bulk-assign` (`workflow.staffing.manage`, chỉ `MANAGER` có `WardCode` hợp lệ): nhận `year` (`2000–2099`), `month` (`1–12`), đúng 2 khung giờ ca trong ngày (`start < end`, không chồng chéo, tổng `<= 8 giờ` từ 16/12/2026), danh sách ngày trong tuần (`daysOfWeek`, mặc định Thứ Hai–Thứ Sáu `1..5`), chế độ chọn toàn bộ cán bộ đủ điều kiện của phường (`applyToAllOfficers = true` hoặc bỏ trống cả `applyToAllOfficers` & `officerIds`) hoặc danh sách `officerIds` cụ thể (`applyToAllOfficers = false` bắt buộc không rỗng; mọi ID phải `IsActive`, cùng `WardCode`, có role `FRONT_DESK_OFFICER`, không mang `MANAGER`, sai → `422 schedule.officer_ineligible`).
  - **Bảo toàn dữ liệu hiện có & tự động bỏ qua ngày bận/vượt trần:** Khi tháng đã có bản `DRAFT` khớp `baseFingerprint` với lịch chính thức, thuật toán giữ nguyên toàn bộ các ca trong bản `DRAFT` đó (ngược lại lấy lịch chính thức làm nền) và chỉ chèn cặp 2 ca mới vào các ngày trống thuộc `daysOfWeek` chưa bắt đầu (`> Now`), không trùng `CalendarClosures`, chưa có ca trong nền, không giao đơn nghỉ `APPROVED` và không làm tuần Thứ Hai–Chủ Nhật (`UTC+07:00`, gồm ca tuần giao tháng liền kề) vượt `48 giờ` (`ShiftDurationRules.CheckWeeklyMaximum`).
  - **Hai chế độ `saveDraft = false | true`:** `saveDraft = false` chỉ tính toán preview + thống kê từng cán bộ (`OfficerSummaries`), không ghi DB. `saveDraft = true` chạy dưới giao dịch và khóa phường `StaffingLocks.Ward`, kiểm tra `ExpectedVersion` + `BaseFingerprint`, từ chối lưu nếu `totalAddedShifts == 0` (`409 schedule.no_slots_added`), tái kiểm `Conflicts` rồi cập nhật `ScheduleRevision` trạng thái `DRAFT`.
  - **Nâng giới hạn ca/tháng:** `MonthlyScheduleService.MaxMonthlySlots` nâng từ `500` lên `2000` ca/tháng đồng bộ cho `Preview`, `Draft` và `BulkAssign` (`400 schedule.batch_limit` / `schedule.invalid_input`). Giới hạn: nếu số lượng cán bộ quá đông khiến tổng ca > 2000/tháng vẫn bị chặn bởi trần mới; không tự động công bố — Manager vẫn duyệt lại và gọi `POST /schedules/{month}/publish`. Nguồn: `MonthlyScheduleContracts.cs`, `MonthlyScheduleService.BulkAssign`, `MonthlySchedulesController.BulkAssign`. Test: `Workflow/BulkMonthlyScheduleTests`.
  - **Lịch sử cập nhật:** 2026-12-14 (`BULK-SCHEDULE-1214`) thêm `WF-WS-12` và nâng `MaxMonthlySlots = 2000`; build Release `0` cảnh báo/`0` lỗi, `417/417` unit test pass (InMemory DB, IAM directory giả).
- Lịch sử: 2026-12-16 (WORK-HOURS-CLAIM-1216) thêm `WF-WS-13` (chỉ nhận hồ sơ mới trong ca); sửa `WF-WS-09` từ "tối thiểu 8 giờ/ngày" thành "không quá 8 giờ/ngày", giữ "không quá 48 giờ/tuần" và thêm kiểm tra giờ ngày/tuần cho mẫu tuần; mã lỗi `daily_hours_insufficient`/`DAILY_HOURS_INSUFFICIENT` đổi thành `daily_hours_exceeded`/`DAILY_HOURS_EXCEEDED`. Build 0/0, test 425/425; chưa deploy.
- Lịch sử: 2026-12-16 (SCHEDULE-GAPS-1216) sửa `WF-WS-11` (chỉ cần ít nhất một ca, ngày lễ/không ca ở giữa được bỏ qua); thêm `WF-WS-14` (không xin nghỉ hồi tố), `WF-WS-15` (ngày đóng cửa hủy/khôi phục ca, tạo ca lẻ chặn ngày đóng cửa), `WF-WS-16` (duyệt nghỉ hủy ca, giữ thống kê), `WF-WS-17` (không cần xác nhận lịch); `WF-WS-07` ghi thêm 2 điểm SkipShiftCheck của WF-WS-13. Migration Workflow `ShiftAutoCancelLinks`. Build 0/0, test 432/432; chưa deploy.
- Lịch sử: 2026-12-17 (LEAVE-DAYS-1217) sửa `WF-WS-11`: ngày không có ca trong khoảng nghỉ tính 0 ngày trong `LeaveStatisticsCalculator` (hạn mức, số dư, thống kê). Không đổi API, không migration. Build 0/0, test 442/442 (InMemory); chưa deploy.
- Lịch sử: 2026-12-16 (ASSIGN-GAPS-1216) thêm `WF-ASSIGN-RESUBMIT-01` (nộp lại khi cán bộ cũ đang nghỉ đã duyệt → tự gỡ, báo Manager), `WF-ASSIGN-STRANDED-01` (Manager xem/gỡ hàng loạt hồ sơ kẹt ở cán bộ bị khóa/rời phường/mất vai trò/lĩnh vực/đang nghỉ), ghi quyết định `WF-PROC-DRAFT-01`. Không migration. Build 0/0, test 438/438; chưa deploy.
- Lịch sử: 2026-12-23 (DB-POOL-1223) thêm `DB-POOL-01` (giới hạn pool kết nối cho IAM/ProcedureCatalog/AnalyticsSystem). Chỉ đổi cấu hình Azure, không đổi code, không migration; đã áp dụng trên Azure mới.

### Vòng đời phường và Manager đóng hồ sơ (23/12/2026, WARD-LIFECYCLE-1223)

- **WARD-LIFECYCLE-01 — Ngừng hoạt động phường theo 2 bước.** `wards.status` chỉ nhận ACTIVE, NOT_ACCEPTING, INACTIVE (`ck_wards_status`, mặc định ACTIVE). Không xóa phường, không đổi mã, không tự chuyển hồ sơ.
  - Tên: bỏ khoảng trắng đầu cuối, 1–255 ký tự, không trùng phường khác (không phân biệt hoa thường). Kiểm tra trùng chỉ áp dụng khi **sửa tên**; tạo phường vẫn chỉ kiểm tra trùng mã.
  - `deactivate` chỉ từ NOT_ACCEPTING, khi không còn hồ sơ SUBMITTED/UNDER_REVIEW/NEED_REVISION và không còn tài khoản nội bộ đang hoạt động thuộc phường (mọi vai trò khác REGISTERED_CITIZEN; tài khoản đã khóa không tính). DOCUMENTS_READY không chặn, luôn trả `documentsReadyCount`.
  - IAM đếm hồ sơ qua API nội bộ của Workflow, không đọc DB Workflow. Không đếm được (lỗi mạng, thiếu trường, thiếu cấu hình) → `503`, không bao giờ coi là 0.
  - NOT_ACCEPTING/INACTIVE chặn tạo nháp và nộp lần đầu. Nộp lại NEED_REVISION, xử lý của cán bộ, công dân hủy nháp không bị chặn.
  - INACTIVE chặn gán phường và tạo tài khoản MANAGER, PROCEDURE_MANAGER, FRONT_DESK_OFFICER vào phường (`409 ward.inactive`).
  - Audit RBAC: `WARD_UPDATED`, `WARD_STOPPED_ACCEPTING`, `WARD_DEACTIVATED`, `WARD_REACTIVATED`; gọi lặp không đổi trạng thái thì không ghi.
  - **Giới hạn:** mở khóa một tài khoản cũ vẫn thuộc phường INACTIVE không bị chặn, nên phường đó có thể lại có cán bộ hoạt động; cần chuyển phường trước khi mở khóa. Kiểm tra trạng thái lúc tạo/nộp là gọi HTTP trước khi lưu, không khóa chung với IAM: yêu cầu nộp đang chạy đúng lúc bấm `stop-accepting` vẫn có thể lọt.
  - Cấu hình IAM: `Workflow:BaseUrl`, `Analytics:ServiceKey` (≥ 32 byte, cùng giá trị với Workflow). Thiếu thì chỉ `deactivate`/`deactivation-check` trả 503.
  - Nguồn: IAM `Persistence/WardAdministration.cs`, `WardApplicationCounter.cs`, `StaffAdministration.cs`; Workflow `IWorkflowDirectory.cs` (`WardAcceptance`), `WorkflowRequests.cs`, `WorkflowAnalyticsSource.WardCounts`.
- **WF-MANAGER-CANCEL-01 — Manager đóng hồ sơ tiền kiểm (chủ dự án duyệt 23/12/2026).** Đây là **ngoại lệ duy nhất** của quy tắc MANAGER chỉ giám sát, không tự đổi trạng thái hồ sơ của cán bộ. Điều kiện: role MANAGER + `workflow.manager.cancel`, đúng phường, không phải hồ sơ của mình, trạng thái SUBMITTED/UNDER_REVIEW/NEED_REVISION, lý do 5–500 ký tự. Không phải từ chối hành chính.
  - Trong một giao dịch: ghi lịch sử → CANCELLED với người đóng và lý do; bỏ tạm dừng hạn; gỡ cán bộ (ghi `RELEASE`, tăng `assignmentVersion`) nếu có. Không mở lại hay nộp lại được.
  - Lần lưu này chỉ phát sự kiện STATUS CANCELLED cho công dân, **không** phát RELEASE cho hàng chờ phường. Ngoại lệ của NOTIFY-TEXT-01: thông báo chứa lý do đóng vì lý do này viết cho công dân. Cán bộ được gỡ không có thông báo riêng.
  - Yêu cầu tham vấn còn mở của hồ sơ không tự đóng; Manager vẫn đóng được như trước.
  - Nguồn: `ManagerCancelRequests.cs`, `WorkflowOutbox.cs`, `NotificationInboxWorker.cs`; quyền seed ở migration IAM `20261223152021_ManagerCancelPermission`.
- Lịch sử: 2026-12-23 (WARD-LIFECYCLE-1223) thêm `WARD-LIFECYCLE-01`, `WF-MANAGER-CANCEL-01`. Migration IAM `20261223151921_WardLifecycle`, `20261223152021_ManagerCancelPermission`. Build 0/0, test 484/484 (InMemory, HTTP giả); chưa deploy.
