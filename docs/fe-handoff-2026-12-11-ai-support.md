# Bàn giao FE — AI hỗ trợ người dân rà soát hồ sơ (11/12/2026)

Người nhận: nhóm FE Web và Mobile (chủ dự án chuyển). Trả lời handoff "AI HỖ TRỢ người dân" ngày 11/12: **chức năng 1** (mục 3 bảng trắng, phần 1–3) và **chức năng 2** (mục 2 bảng trắng, phần 4).
Trạng thái BE: **source xong, chưa deploy AIOCR**. Cả hai chức năng cùng deploy một lần (chỉ AIOCR).

Chi tiết API: `docs/api-guide.md` mục "AI hỗ trợ người dân rà soát hồ sơ — 11/12/2026". Ràng buộc: `docs/system-constraints.md` AI-CITIZEN-PRECHECK-01, AI-VERIFY-02, AI-CACHE-01, AI-QUOTA-SPLIT-01, AI-FORM-LINE-01.

## Khác với đề xuất của FE

| Đề xuất FE | BE đã làm |
|---|---|
| Hạn mức `citizen-assist` 5/ngày | **3/ngày/người**, không trừ 30 lượt chung (đổi bằng `Assistant__DailyCitizenAssistPerUser`) |
| Cache bảng DB, giữ 7 ngày | **Cache trong bộ nhớ, 24 giờ**; mất khi AIOCR khởi động lại |
| `items[].files[]` có `kind`, `id`, `fileName`, `analyzed`, `skipReason` | Như đề xuất. Thêm `generalPoints` (điểm không thuộc mục nào) và một item `checklistId = null` cho tệp chưa gắn mục |
| Bỏ `isValid` khỏi verify | **Giữ `isValid`** để không vỡ màn cũ; FE đổi nhãn theo bảng dưới |

## 1. Kiểm từng giấy tờ — `POST /api/v1/ai-ocr/documents/verify` (Web đang dùng, Mobile bật lại)

- Nút: **"AI hỗ trợ kiểm tra"**.
- Nhãn kết quả: `isValid = true` → "AI chưa thấy điểm cần xem lại"; `false` → "AI gợi ý bạn xem lại". Không dùng màu xanh "đạt"; dùng màu trung tính/vàng.
- Hiện `qualityIssues` kèm `howToFix` (mảng mới, có thể rỗng) và **luôn** hiện `disclaimer`.
- `cached = true`: có thể ghi nhỏ "Kết quả lần kiểm trước (tệp chưa đổi)".
- Giấy tờ DOCX giờ kiểm được (trước đây 415). DOCX rỗng → 422 `ai.docx_empty`.
- Người dân: chỉ hiện nút khi hồ sơ `DRAFT`/`NEED_REVISION`; gọi khi trạng thái khác → 409 `ai.application_not_editable`.
- Mobile: nâng timeout verify từ 90 lên **180 giây**.

## 2. Rà soát cả hồ sơ — `POST /api/v1/ai-ocr/applications/{id}/citizen-assist` (mới)

- Đặt thẻ **"AI hỗ trợ rà soát cả hồ sơ"** phía trên nút gửi tiền kiểm (Web `DossierChecklistView`; Mobile `record/[id]/supplement.tsx`, chỉ đọc ở `documents.tsx`). Ẩn khi hồ sơ không ở `DRAFT`/`NEED_REVISION`.
- **Không khóa nút gửi** theo kết quả AI. AI không sửa/thay tệp; nút "Thay tệp" (nếu có) chỉ dẫn tới đúng mục để người dân tự làm.
- Loading: "AI đang hỗ trợ xem hồ sơ… (có thể mất đến 2 phút)". Timeout client 180 giây.
- Hiển thị:
  - `overall`: `NO_POINTS_FOUND` → "AI chưa thấy điểm cần xem lại"; `HAS_POINTS_TO_REVIEW` → "AI gợi ý bạn xem lại"; `NOT_ENOUGH_DATA` → "AI chưa đủ dữ liệu để hỗ trợ".
  - `summary`, rồi `items` theo mục: tên mục, tệp (`analyzed=false` thì hiện `skipReason`), các `points` (`SHOULD_REVIEW` nổi hơn `INFO`) kèm `howToFix`.
  - `missingRequired`, `generalPoints`, `crossChecks` (`MATCH`/`MISMATCH`/`NOT_FOUND`; số định danh đã được BE che, ví dụ `0012…890`).
  - **Luôn** hiện `disclaimer` và `LegalNotice`.
- Lỗi:

| Mã | Hiển thị |
|---|---|
| 409 `ai.application_not_editable` | "Hồ sơ đã gửi, AI hỗ trợ chỉ dùng khi bạn còn sửa được hồ sơ." Ẩn thẻ. |
| 422 `ai.dossier_empty` | "Bạn chưa có tờ khai hoặc giấy tờ nào để AI xem." |
| 429 `ai.feature_quota_exceeded` | Dùng `title` của ProblemDetails (hết 3 lượt rà soát hôm nay). |
| 429 `ai.daily_limit_reached` / `ai.provider_busy` | Dùng `title`; đọc `Retry-After` nếu có. |
| 504 `ai.timeout` | "AI phản hồi quá lâu, vui lòng thử lại." Cho bấm lại thủ công, không tự gọi lại. |

## 3. Kiểm sau khi BE deploy

1. Hồ sơ nháp có tờ khai + 1 giấy tờ → rà soát cả hồ sơ → có `disclaimer`, không có chữ "hợp lệ/đạt".
2. Bấm lại ngay khi chưa đổi tệp → `cached = true`; số lượt AI không tăng.
3. Thay một tệp → bấm lại → `cached = false`.
4. Bấm lần thứ 4 trong ngày với tệp khác nhau → 429 `ai.feature_quota_exceeded`; chat vẫn dùng được.
5. Gửi tiền kiểm → thẻ ẩn; gọi thẳng API → 409.
6. Giấy tờ DOCX → "AI hỗ trợ kiểm tra" trả kết quả (không còn 415).
7. Tài khoản khác gọi `citizen-assist` cho hồ sơ không phải của mình → 403/404.

## 4. AI hỗ trợ điền từng dòng — `POST /api/v1/ai-ocr/form-lines/assist` (mới, chỉ Web)

Chi tiết API: `docs/api-guide.md` mục "AI hỗ trợ điền từng dòng tờ khai — 11/12/2026". Mobile không làm (không có trình điền tờ khai).

**Khác với đề xuất của FE:** hạn mức **20 lượt/ngày/người** (không trừ lượt chat); cache lần bấm đầu trong bộ nhớ 7 ngày; khi RAG tắt AI vẫn trả lời theo chữ của mẫu (`grounded = false`, `citations = []`). Request/response giữ đúng đề xuất, thêm `cached`.

**`DocxOnlineEditor` (`src/components/documents/DocxOnlineEditor.tsx`):**
1. Prop mới `lineAssist?: { applicationId; checklistId; templateId }`. `DossierChecklistView` truyền khi người dân mở mục có `formTemplateId` (hoặc một mẫu trong `forms[]`) và `readOnly = false`, hồ sơ `DRAFT`/`NEED_REVISION`. Màn cán bộ không truyền.
2. Theo dõi `selectionChange`: lấy đoạn chứa con trỏ, `paraId` (`paraIdOf(range.from)`) và chữ của đoạn (cắt 500 ký tự).
3. Nút **"AI hỗ trợ dòng này"** (icon sparkle) trên thanh công cụ, bật khi con trỏ ở đoạn có chữ. Nên có thêm icon "?" ở lề đoạn đang đặt con trỏ.
4. Bấm → gọi API với `lineKey = paraId` (bỏ trống nếu rỗng), `lineText`, `conversation = []`, `question = null`. Mở bảng bên phải (điện thoại thì phủ lên), tiêu đề "AI hỗ trợ điền dòng này":
   - trích dòng đang hỏi (in nghiêng, có viền);
   - `answer` → "Cách ghi" (`howToWrite`) → "Ví dụ minh họa, không phải thông tin của bạn" (`example`) → "Lỗi hay gặp" → "Xem thông tin ở" (`lookAt`) → "Nên hỏi cán bộ khi…" (`askOfficerWhen`) → nguồn `[n]` (`citations`); bỏ khối rỗng/null;
   - nút cho `suggestedQuestions` và ô hỏi thêm (≤ 1000 ký tự);
   - luôn có `disclaimer` cuối bảng.
5. Hỏi tiếp: gửi `question` và `conversation` = các lượt trước của dòng đó (tối đa 6 lượt gần nhất, `role` là `user`/`assistant`, nội dung assistant là `answer`). Giữ hội thoại theo `lineKey` (hoặc chữ dòng khi không có `paraId`); quay lại dòng cũ thì hiện lại. Đổi mẫu/đóng editor/đổi hồ sơ: hủy request (AbortController) và xóa hội thoại.
6. **Không có** nút "Điền vào tờ khai"/"Áp dụng". Chỉ "Sao chép ví dụ" (tùy chọn). Không đánh dấu tài liệu là "chưa lưu".
7. Timeout client 180 giây. Lỗi hiện trong bảng, không đóng editor, không mất nội dung đang điền:

| Mã | Hiển thị |
|---|---|
| 409 `ai.application_not_editable` | "Hồ sơ đã gửi, không dùng AI hỗ trợ điền được nữa." |
| 404 `ai.template_not_in_checklist` / `ai.template_not_found` | "Không tìm thấy mẫu tờ khai này, hãy tải lại trang." |
| 429 `ai.feature_quota_exceeded` / `ai.daily_limit_reached` | Dùng `title`; đọc `Retry-After` nếu có. |
| 504 `ai.timeout` | "AI phản hồi quá lâu, vui lòng thử lại." |

**Kiểm sau khi BE deploy:**
1. Đặt con trỏ ở "Nơi cư trú" → bấm → bảng trích đúng dòng, `matchedTemplateLine = true`, ví dụ là dữ liệu giả; tài liệu không bị sửa.
2. Tài khoản khác bấm cùng dòng của cùng mẫu → `cached = true`, không tăng lượt AI.
3. Hỏi "Tôi ở trọ thì ghi thế nào?" → trả lời trong phạm vi dòng; `cached = false`.
4. Sang dòng khác → hội thoại mới; quay lại → thấy hội thoại cũ.
5. Hỏi chuyện ngoài dòng → AI từ chối lịch sự, gợi ý trợ lý hỏi đáp.
6. Gửi tiền kiểm rồi mở lại editor (chỉ xem) → không có nút.
