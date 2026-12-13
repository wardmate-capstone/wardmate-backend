# Handoff FE — Làm rõ số liệu sử dụng trợ lý AI (13/12/2026)

- **Mã việc:** AI-USAGE-STATS-1213, quy tắc `AI-USAGE-STATS-01`. API: `docs/api-guide.md` mục "Làm rõ số liệu sử dụng trợ lý AI — 13/12/2026".
- **Trạng thái BE:** source xong, build 0/0, test 404/404. **Chưa deploy** (chỉ AIOCR).
- **Màn:** màn thống kê/sử dụng AI đang gọi `GET /api/v1/ai/knowledge/usage`. Các trường cũ giữ nguyên; dùng khối mới `summary`.

## Hiển thị đề xuất

1. **Dòng kỳ thống kê** ở đầu: "Kỳ thống kê: 01/12/2026 – 07/12/2026 (7 ngày, giờ Việt Nam)" từ `summary.from`, `summary.to`, `summary.days`.
2. **Thẻ số liệu tách rõ:**
   - "Tổng lượt sử dụng" = `totalRequests` (phụ: thành công `success`, lỗi `failed`).
   - "Số người dùng duy nhất" = `uniqueUsers` (phụ: "tài khoản đã đăng nhập").
   - "Lượt của khách chưa đăng nhập" = `guestRequests` (phụ: "không đếm được số khách").
   - "Lượt bị từ chối do hết hạn mức" = `rejected`.
   - Nếu màn chỉ nói về chatbot: dùng `chatRequests` và `chatUniqueUsers`.
3. **Bảng theo chức năng** (`byOperation`): cột Chức năng (`label`), Lượt, Người dùng duy nhất, Lỗi, Bị từ chối. **Không** có dòng "Tổng" cộng cột người dùng; dòng tổng lấy từ `summary.uniqueUsers`.
4. **Biểu đồ theo ngày** (`byDate`): 2 đường "Lượt" và "Người dùng". Chú thích: "Số người mỗi ngày không cộng dồn được".
5. **Chú thích nguồn** cuối màn: `summary.dataSource` + "Cập nhật lúc …" (`generatedAtUtc` đổi sang giờ VN). Biểu tượng (i) cạnh mỗi thẻ hiện `definitions[].meaning` theo `field`.

## Kiểm thử sau deploy

1. Một tài khoản hỏi chatbot 3 lần → `totalRequests` tăng 3, `uniqueUsers` tăng 1.
2. Khách chưa đăng nhập hỏi 2 lần → `guestRequests` tăng 2, `uniqueUsers` không đổi.
3. Chọn kỳ 1 ngày rồi 7 ngày → `days` và ngày hiển thị khớp; quá 93 ngày → 400 `ai.invalid_range`.
