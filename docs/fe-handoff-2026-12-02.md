# Bàn giao FE — 02/12/2026

Người nhận: nhóm FE (chủ dự án chuyển). Backend đã deploy; không cần chờ BE.

| # | Việc | Màn hình | Mức |
|---|---|---|---|
| 1 | Nút "Dùng lại" cho nguồn kiến thức AI bị tắt tay | Quản lý thủ tục → Kho kiến thức AI | Vừa |

---

## 1. Kho kiến thức AI: nút "Dùng lại" (KB-STALE-02)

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
