# Bàn giao FE — Đã chuyển backend sang Azure mới (23/12/2026)

> **ĐỔI NGAY.** Backend mới đã chạy từ 23/12/2026. Bên cũ (`bravetree-f6485744`) đã dừng, web chỉ dùng lại được khi FE đổi địa chỉ và deploy.

## 1. FE đổi địa chỉ API

Đổi các biến sau trên Vercel (và `.env.local` khi chạy máy), rồi deploy lại FE:

```
VITE_API_BASE_URL=https://wardmate-gateway.blacksky-02612cf9.japaneast.azurecontainerapps.io
VITE_CATALOG_API_URL=https://wardmate-gateway.blacksky-02612cf9.japaneast.azurecontainerapps.io
VITE_WORKFLOW_API_URL=https://wardmate-gateway.blacksky-02612cf9.japaneast.azurecontainerapps.io
VITE_DOCUMENT_FORM_API_URL=https://wardmate-gateway.blacksky-02612cf9.japaneast.azurecontainerapps.io
VITE_ANALYTICS_API_URL=https://wardmate-gateway.blacksky-02612cf9.japaneast.azurecontainerapps.io
```

SignalR qua Gateway: `/api/analytics-system/hubs/notifications` (không có `/hubs/notifications` ở Gateway, gọi sẽ 404). Nếu FE đang nối thẳng analytics thì đổi sang `https://wardmate-analytics-system.blacksky-02612cf9.japaneast.azurecontainerapps.io/hubs/notifications`. Tìm trong code FE và app mobile xem còn chỗ nào ghi cứng `bravetree-f6485744` không.

## 2. Người dùng sẽ thấy gì

- Hệ thống gián đoạn từ 10:02 ngày 23/12 đến khi FE deploy lại.
- Khóa đăng nhập giữ nguyên, nên không phải đăng nhập lại vì đổi khóa.
- Tài khoản, hồ sơ, thủ tục không đổi. Tệp đã tải lên được chép sang, không phải tải lại.
- Lần gọi đầu sau khi để lâu có thể chậm vì dịch vụ tự tắt lúc rảnh.
- Mã QR đã in trước đây trỏ về địa chỉ cũ, không còn mở được.

## 3. Kiểm tra sau khi đổi

1. Mở trang chủ, xem danh sách thủ tục khi chưa đăng nhập.
2. Đăng nhập, mở danh sách hồ sơ.
3. Mở một PDF gốc thủ tục và một tệp đã nộp từ trước.
4. Nộp một hồ sơ thử có kèm tệp.
5. Kiểm tra thông báo hiện ngay, không cần tải lại trang.

Không có API nào đổi route hay dữ liệu trong lần chuyển này. Báo lỗi kèm: route, mã HTTP, `code`, `traceId`, thời điểm gọi.
