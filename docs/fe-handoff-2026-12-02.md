# Bàn giao FE — 02/12/2026

Người nhận: nhóm FE (chủ dự án chuyển). Backend đã deploy cả hai phần; không cần chờ BE.

| # | Việc | Màn hình | Mức |
|---|---|---|---|
| 1 | Tách "Đặt lại mật khẩu" thành 3 bước | Quên mật khẩu, Đổi mật khẩu (tài khoản) | Vừa |
| 2 | Nút "Dùng lại" cho nguồn kiến thức AI bị tắt tay | Quản lý thủ tục → Kho kiến thức AI | Vừa |

---

## 1. Quên mật khẩu / Đổi mật khẩu: 3 bước

**Hiện trạng (chủ dự án kiểm 02/12):** màn "Bước 2/2 – Đặt lại mật khẩu" gộp ô mã OTP với 2 ô mật khẩu mới và một nút "Đặt lại mật khẩu". Người dùng phải nhập mật khẩu mới trước khi biết mã có đúng không.

**Cần sửa:** 3 bước riêng.

| Bước | Hiển thị | Bấm | Gọi API |
|---|---|---|---|
| 1/3 Nhập tài khoản | Ô email hoặc tên đăng nhập | "Gửi mã" | `POST /api/v1/auth/password-otp/request` |
| 2/3 Nhập mã | Thông báo "đã gửi mã…", ô 6 chữ số, lưu ý (Spam, hiệu lực 5 phút, chờ 60 giây, sai 5 lần), nút "Gửi lại mã" (khóa 60 giây) | "Xác nhận" | Không gọi API (xem lưu ý dưới) |
| 3/3 Mật khẩu mới | Mật khẩu mới, xác nhận, gợi ý quy tắc | "Đổi mật khẩu" | `POST /api/v1/auth/password-otp/verify-and-change` |

**Gọi API:**
- Mọi request phải có header `X-CSRF-Protection: 1`. Thiếu header → 403 `iam.csrf_rejected`.
- **Bước 1**, body `{ "emailOrUsername": "...", "channel": "EMAIL", "purpose": "FORGOT_PASSWORD" }`.
  - Luôn trả 202 với câu chung, kể cả khi tài khoản không tồn tại (không lộ tài khoản). FE chuyển sang bước 2.
  - Lỗi: 400 dữ liệu sai, 429 gửi quá nhanh, 503 `iam.email_unavailable`. Khi 503, ở lại bước 1 và báo "Dịch vụ Email tạm thời chưa sẵn sàng".
- **Bước 2**: chỉ kiểm định dạng 6 chữ số rồi sang bước 3, giữ mã trong state của trang. **Hiện BE chưa có API kiểm mã riêng**; mã được kiểm ở bước 3.
- **Bước 3**, body `{ "emailOrUsername", "otp", "newPassword", "confirmNewPassword", "purpose" }`.
  - Quy tắc mật khẩu (kiểm cả ở FE cho người dùng thấy sớm): ≥ 8 ký tự, có chữ hoa, chữ thường, số, ký tự đặc biệt; tối đa 72 byte UTF-8; hai ô phải khớp.
  - 200: báo thành công, về trang đăng nhập (BE thu hồi mọi phiên đăng nhập khi đổi mật khẩu, nên với Đổi mật khẩu FE đăng xuất và yêu cầu đăng nhập lại).
  - 400 `iam.otp_invalid` (mã sai, đã dùng, hết hạn hoặc sai quá 5 lần): **quay về bước 2**, xóa ô mã, giữ mật khẩu đã nhập (hoặc xóa, tùy UX), hiện câu lỗi từ `detail` và gợi ý "Gửi lại mã".
  - 400 lỗi mật khẩu (`errors.newPassword`, `errors.confirmNewPassword`): ở lại bước 3, hiện lỗi dưới ô tương ứng.
- **Đổi mật khẩu khi đã đăng nhập**: cùng 3 bước, `purpose: "CHANGE_PASSWORD"`, gửi kèm token đăng nhập. Bước 1 có thể điền sẵn tài khoản đang đăng nhập.
- **Nút "Quay lại"** ở bước 2/3 về bước trước, không gửi lại mã. "Gửi lại mã" gọi lại bước 1; mã cũ hết hiệu lực khi có mã mới.

**Kiểm sau khi sửa:**
1. Nhập tài khoản → bước 2 hiện, có mail.
2. Nhập mã sai → bước 3 → "Đổi mật khẩu" → quay về bước 2 kèm lỗi.
3. Nhập mã đúng → đổi được, đăng nhập bằng mật khẩu mới.
4. Dùng lại mã cũ → bị từ chối.
5. Bấm "Gửi lại mã" trước 60 giây → nút bị khóa.

> Nếu chủ dự án muốn bước 2 báo đúng/sai mã ngay khi bấm "Xác nhận", BE cần thêm API kiểm mã không tiêu hao mã. Đây là việc BE riêng, chưa làm. Khi có API, FE gọi ở bước 2; luồng còn lại giữ nguyên.

---

## 2. Kho kiến thức AI: nút "Dùng lại" (KB-STALE-02)

**Hiện trạng:** ở dòng nguồn "Thủ tục (đồng bộ)" FE đã thay nút "Dùng lại" bằng chữ "Theo thủ tục"; menu "Khác" chỉ có "Chia lại nội dung", "Chuẩn bị lại cho AI". Nguồn bị Quản lý thủ tục tự tắt không còn cách bật lại trên giao diện.

**BE đã có (deploy 02/12):** mỗi nguồn trong `GET /api/v1/ai/knowledge/documents` và chi tiết `GET /api/v1/ai/knowledge/documents/{id}` có trường `inactiveReason`:

| `isActive` | `inactiveReason` | Nghĩa | FE hiển thị |
|---|---|---|---|
| true | null | Đang dùng | Như hiện tại (nút "Ngừng dùng") |
| false | `PROCEDURE_UNPUBLISHED` | Hệ thống tắt vì thủ tục bị ẩn | Nhãn "Theo thủ tục" + gợi ý: "Tự dùng lại khi thủ tục công khai lại và bấm Đồng bộ". Không hiện nút "Dùng lại". |
| false | `MANUAL` | Quản lý thủ tục tự tắt | **Nút "Dùng lại"** (mọi loại nguồn: thủ tục, PDF, văn bản, FAQ) |

**Nút "Dùng lại"**:
- Gọi `POST /api/v1/ai/knowledge/documents/{id}/activation` với body `{ "expectedRevision": "<revision hiện tại>", "isActive": true }`.
- 200: cập nhật dòng.
- 409 `knowledge.revision_conflict`: tải lại danh sách rồi thử lại.
- 409 `knowledge.no_change`: nguồn đã đang dùng, tải lại.
- "Ngừng dùng" giữ nguyên (`isActive: false`); nguồn tắt bằng nút này sẽ có `inactiveReason = MANUAL` và **không** tự bật lại khi Đồng bộ.

**Kết quả Đồng bộ:**
- `POST /api/v1/ai/knowledge/procedures/{procedureId}/sync` có thêm `outcome = "REACTIVATED"`. Thông báo cho người dùng: "Thủ tục đã công khai lại, nguồn AI được dùng lại".
- `POST /api/v1/ai/knowledge/procedures/sync` có thêm số `reactivated`; hiển thị cạnh created/updated/unchanged/deactivated.

**Kiểm sau khi sửa:**
1. Tắt tay một nguồn → dòng hiện "Dùng lại" → bấm → về "Đang dùng".
2. Ẩn một thủ tục đã đồng bộ, chờ tác vụ tự tắt (tối đa 60 phút) hoặc bấm Đồng bộ → dòng hiện "Theo thủ tục".
3. Công khai lại thủ tục → bấm Đồng bộ → thông báo "dùng lại", dòng về "Đang dùng".

Chi tiết API: `docs/api-guide.md` (mục Kho kiến thức, KB-STALE-02); ràng buộc: `docs/system-constraints.md` KB-STALE-02.
