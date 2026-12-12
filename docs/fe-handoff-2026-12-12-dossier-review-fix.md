# Handoff FE — Sửa AI rà soát hồ sơ nhận nhầm tờ khai là Giấy chứng nhận (12/12/2026)

Trả lời yêu cầu FE Web ngày 11/12/2026 "Sửa AI hỗ trợ cán bộ rà soát hồ sơ (`dossier-assist`) trả lời sai".

- **Mã việc:** AI-DOSSIER-FIX-1211. Quy tắc: AI-DOSSIER-GUARD-01, AI-REVIEW-STABLE-01, AI-OFFICER-ASSIST-01 (cập nhật) trong `docs/system-constraints.md`.
- **Chi tiết API:** `docs/api-guide.md`, mục "Sửa AI rà soát hồ sơ trả lời sai loại giấy tờ — 11/12/2026".
- **Trạng thái:** đã deploy AIOCR (image `dossierfix-20261211-01`); `kha`/`main`/`deploy` cùng ở `f8da62d`. **Chờ FE nghiệm thu.**

## 1. Không đổi gì phía gọi API

- Hai API vẫn giữ nguyên route, body và hợp đồng JSON:
  - `POST /api/v1/ai-ocr/applications/{applicationId}/dossier-assist` (cán bộ)
  - `POST /api/v1/ai-ocr/applications/{applicationId}/citizen-assist` (người dân)
- Không có trường mới. FE **không cần sửa code** để nhận bản sửa; chỉ nội dung kết quả thay đổi.

## 2. BE đã sửa gì (đối chiếu mục 3 của yêu cầu FE)

| Đề xuất FE | BE đã làm |
|---|---|
| 3.1 Prompt cán bộ | AI kiểm loại giấy tờ thực tế của từng tệp so với tên mục. Mục đã có tệp nhưng sai loại thì ghi vào `issues` là "sai loại giấy tờ", không ghi "thiếu". Chỉ trích `extractedFields` từ tờ khai (SUBMISSION); trường tờ khai bỏ trống ghi vào `issues`. Chỉ đối chiếu với giấy tờ đúng loại, không đối chiếu tờ khai với tờ khai. |
| 3.2 Dữ liệu gửi AI | Cán bộ nhận yêu cầu bản chính/bản sao, số lượng, ghi chú của từng mục. Mỗi mục được ghi "(tờ khai theo mẫu)" hoặc "(giấy tờ: cần ảnh/bản scan của giấy thật)", đọc từ `formTemplateId`/`forms[]`. Áp dụng cho cả cán bộ và người dân. |
| 3.3 Ổn định kết quả | Rà soát hồ sơ (cán bộ, người dân) và `documents/verify` gửi `temperature` 0.2; chat và form-line giữ mặc định. Có khóa `Gemini:ReviewModel` để dùng model riêng, **hiện để trống** (vẫn dùng model chung; đổi model cần chủ dự án duyệt). Trường `model` trả đúng model đã dùng. |
| 3.4 Kiểm tra cứng | Có, xem mục 3. Người dân: chạy trước khi lưu cache. |
| 3.4b Unit test | 9 ca trong `tests/WardMate.UnitTests/Aiocr/DossierGuardTests.cs`, dựng lại đúng bộ tệp của hồ sơ HS-…114. |
| 3.5 Không đổi hợp đồng | Đúng, không thêm trường. |

## 3. Kiểm tra cứng của BE (không phụ thuộc AI)

**Khi nào áp dụng:** một tệp **Word (DOCX)** gắn vào mục **giấy tờ** (mục không có mẫu tờ khai), mà nội dung giống tờ khai của cùng hồ sơ. "Giống" nghĩa là:
- cùng số hiệu "Mẫu số …" (ví dụ "Mẫu số 09/ĐK"); hoặc
- từ 80% nhãn dòng trở lên trùng nhau (nhãn là phần trước dấu `:`), dù giá trị đã điền khác nhau.

**Kết quả cán bộ (`dossier-assist`):**
- `issues` có thêm dòng: `Tệp "<tên tệp>" ở mục "<tên mục>" có nội dung giống tờ khai "<tên tờ khai>", cần kiểm tra lại loại giấy tờ.`
- Bỏ mọi `crossChecks` và `extractedFields` có nguồn là tệp đó.
- `overallAssessment` luôn là `NEEDS_ATTENTION`.

**Kết quả người dân (`citizen-assist`):**
- `items[]` của đúng mục đó có thêm điểm `SHOULD_REVIEW`: "Tệp "…" có nội dung giống tờ khai, không phải giấy tờ mục này yêu cầu." Cách sửa: "Thay bằng ảnh hoặc bản scan của giấy tờ "<tên mục>" thật."
- Bỏ `crossChecks` lấy từ tệp đó.
- `overall` không bao giờ là `NO_POINTS_FOUND`.

**Cả hai:** nếu AI ghi một mục là "thiếu" trong khi mục đó đã có tệp được phân tích, BE đổi thành "Mục "…" đã có tệp nhưng AI không thấy đúng loại giấy tờ yêu cầu, cần xem lại tệp." (cán bộ: trong `issues`; người dân: điểm của mục đó).

**Không chặn được:**
- Ảnh hoặc PDF sai loại giấy tờ (ví dụ ảnh CCCD nộp vào mục Giấy khai sinh): vẫn do AI nhận ra theo prompt mới.
- Hồ sơ không có tờ khai DOCX, hoặc gọi API với `includeSubmissions = false`.

## 4. Phía FE

- Phần FE tự làm theo mục 5 của yêu cầu (không cần chờ BE): bỏ mã thô `NO_ISSUES_FOUND`, đổi nhãn sang cách nói tham khảo ("AI chưa thấy điểm bất thường"), bỏ màu xanh "đạt". BE đồng ý.
- `issues` có thể dài hơn trước (thêm dòng sai loại, dòng trường bỏ trống). Nên hiển thị dạng danh sách, không cắt.
- `extractedFields` có thể ít hơn trước vì BE bỏ trường lấy từ tệp sai loại.

## 5. Kiểm thử chấp nhận

Dùng hồ sơ `HS-20261210-00000114` (`d2cf047b-f754-474c-87fb-5dae90534e6b`). Nếu hồ sơ đã đổi trạng thái, dựng lại: tờ khai Mẫu 09/ĐK còn trống vài trường, và tải bản Word Mẫu 09/ĐK đã điền vào mục "Bản gốc Giấy chứng nhận đã cấp".

Bấm `dossier-assist` **5 lần liên tiếp**. Cả 5 lần phải:
1. Trả `NEEDS_ATTENTION`, không bao giờ `NO_ISSUES_FOUND`. *(BE bảo đảm bằng kiểm tra cứng.)*
2. Có issue nói tệp `Mau_09_DK_da_dien.docx` ở mục Giấy chứng nhận giống tờ khai hoặc sai loại giấy tờ, không còn "thiếu Giấy chứng nhận" trong `missingItems`. *(BE bảo đảm.)*
3. Không có `crossChecks`/`extractedFields` nào lấy nguồn `Mau_09_DK_da_dien.docx`. *(BE bảo đảm.)*
4. `extractedFields.source` là `Mau so 09-DK.docx`. *(Do AI theo prompt mới; BE chỉ bảo đảm không còn trường lấy từ tệp sai loại.)*
5. Có issue về các trường bỏ trống trong tờ khai (địa chỉ, nội dung biến động, lý do biến động). *(Do AI; có thể khác nhau giữa các lần.)*

Kiểm thêm:
- **Người dân:** chủ hồ sơ của một hồ sơ `DRAFT`/`NEED_REVISION` có cùng bộ tệp bấm `citizen-assist` → mục Giấy chứng nhận có điểm "giống tờ khai", `overall = HAS_POINTS_TO_REVIEW`.
- **Không sửa quá tay:** hồ sơ đúng (tờ khai đủ + ảnh Giấy chứng nhận thật) vẫn có thể ra `NO_ISSUES_FOUND` hoặc chỉ có lưu ý nhỏ.

Khi báo lỗi, gửi kèm toàn bộ JSON trả về, thời điểm bấm và `applicationId`. Không gửi token.

## 6. Lưu ý

- Kết quả `citizen-assist` lưu cache 24 giờ trong bộ nhớ. Bản deploy đã khởi động lại AIOCR nên kết quả cũ (sai) không còn.
- Mỗi lần bấm `dossier-assist` vẫn tốn một lượt AI của cán bộ. Bấm 5 lần để kiểm là bình thường.
- AI vẫn chỉ để tham khảo. Cán bộ tự quyết, kết quả không làm đổi trạng thái hồ sơ.
