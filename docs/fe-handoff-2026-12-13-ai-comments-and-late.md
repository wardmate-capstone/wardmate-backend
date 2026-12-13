# Handoff FE — Thêm nhận xét từ gợi ý AI và theo dõi hồ sơ trễ hạn (13/12/2026)

- **Mã việc:** REVIEW-AI-DEADLINE-1213. Quy tắc `AI-REVIEW-COMMENT-01`, `DEADLINE-OUTCOME-01`. API: `docs/api-guide.md` mục cùng tên ngày 13/12/2026.
- **Trạng thái BE:** source xong, build 0/0, test 412/412. **Chưa deploy** (AIOCR, ApplicationWorkflow + migration).

## 1. Màn AI rà soát hồ sơ của cán bộ

1. Dùng mảng mới `findings` thay cho việc tự ghép `issues`/`missingItems`. Mỗi dòng: `message` + nút **Thêm vào nhận xét**.
2. Bấm nút → mở hộp nhận xét đã điền sẵn:
   - Mục: `targetLabel` (khóa theo `targetType`/`targetId`). Nếu `targetType = null` → cho cán bộ chọn mục checklist (hoặc ô tờ khai) trước khi lưu.
   - Nội dung: `suggestedComment`, cán bộ sửa được.
3. Lưu → `POST /api/v1/officer/applications/{id}/comments` với `{ versionNumber, targetType, targetId, fieldLabel: targetLabel, commentText, source: "AI_SUGGESTION" }`. Thành công → nút đổi thành "Đã thêm" (FE tự nhớ theo `finding.id` trong phiên làm việc).
4. Nút **Thêm tất cả** (chỉ các phát hiện đã có mục): `POST .../comments/batch` với `{ comments: [...] }`, tối đa 20. Lỗi 400 `application.invalid_target` → không mục nào được thêm, hiện `detail`.
5. Chỉ hiện nút khi hồ sơ `UNDER_REVIEW` và người xem là cán bộ đang thụ lý (giống nút nhận xét hiện có).
6. Danh sách nhận xét: `source = AI_SUGGESTION` → nhãn nhỏ "Từ gợi ý AI".

## 2. Hồ sơ trễ hạn

1. **Danh sách hồ sơ (cán bộ, Manager):** cột/nhãn theo `deadlineOutcome`:
   `LATE` → "Hoàn thành trễ hạn" (đỏ nhạt), `OVERDUE` → "Quá hạn" (đỏ), `ON_TIME` → "Đúng hạn", `PENDING` → "Trong hạn", `CLOSED`/`UNKNOWN`/`NOT_APPLICABLE` → để trống hoặc xám.
2. **Bộ lọc:** thêm lựa chọn "Từng quá hạn" → `?deadlineOutcome=LATE,OVERDUE`; "Hoàn thành trễ" → `LATE`.
3. **Chi tiết hồ sơ:** hiện `deadlineOutcome` và "Trễ X giờ Y phút làm việc" từ `lateWorkingMinutes` (đổi phút → giờ/phút). Lịch sử đã có câu "Xác nhận sau hạn tiền kiểm …" cho hồ sơ xác nhận từ nay.
4. **Thống kê:** khi bấm số "Hoàn thành trễ", mở danh sách cán bộ với `deadlineOutcome=LATE` (kèm `procedureId`/`assignee` nếu đang xem theo thủ tục/cán bộ).
5. Không chặn nút "Xác nhận sẵn sàng" khi quá hạn; có thể hiện cảnh báo "Hồ sơ đã quá hạn, lần xác nhận này sẽ được ghi là trễ hạn".

## 3. Kiểm thử sau deploy

1. Cán bộ chạy AI rà soát hồ sơ HS-20261210-00000114 → `findings` có dòng gắn mục "Bản gốc Giấy chứng nhận đã cấp"; bấm thêm → nhận xét xuất hiện, nhãn "Từ gợi ý AI".
2. "Thêm tất cả" với 1 mục đã bị xóa khỏi phiên bản → 400, không thêm nhận xét nào.
3. Hồ sơ quá hạn → xác nhận sẵn sàng → danh sách vẫn hiện "Hoàn thành trễ hạn"; lọc `LATE` có hồ sơ đó; lịch sử có câu trễ hạn.
4. Hồ sơ cũ đã tiếp nhận sau hạn → `deadlineOutcome = LATE` (không có câu trễ trong lịch sử).
