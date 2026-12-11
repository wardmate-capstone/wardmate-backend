# Bàn giao FE/Mobile — Kiểm tra và bật thông báo đẩy (PUSH-01) — 2026-12-09

Gửi: nhóm FE/Mobile (qua chủ dự án).
Mục đích: backend đã có sẵn chức năng gửi thông báo đẩy qua Firebase Cloud Messaging (FCM, miễn phí), nhưng **đang tắt** trên Azure. Để bật, backend cần một số thông tin chỉ phía Mobile có. Nhờ nhóm kiểm tra các mục dưới đây và trả lời chủ dự án.

## 1. Tình trạng hiện tại (đã kiểm 09/12)

| Hạng mục | Trạng thái |
|---|---|
| Code gửi push (AnalyticsSystem) | Có, tắt mặc định |
| API đăng ký thiết bị | Có trên Azure: `PUT /api/v1/system/push-devices` |
| Bảng `push_devices` trong DB | Có |
| Số thiết bị đã đăng ký | **0**. App chưa gửi token nào lên |
| Khóa Firebase trên Azure | **Chưa có** |
| `GET /api/v1/system/app-config` → `pushEnabled` | `false` |

Như vậy, hiện cả hai phía đều chưa sẵn sàng: backend chưa có khóa Firebase, và app chưa gửi token.

## 2. Nhờ nhóm FE/Mobile kiểm tra và trả lời

1. **App Mobile đã có dự án Firebase chưa?**
   - Có thể dò bằng cách tìm trong source app các file `google-services.json` (Android), `GoogleService-Info.plist` (iOS), hoặc thư viện `firebase_messaging` / `@react-native-firebase/messaging` / `firebase/messaging`.
   - Nếu có, cho biết **tên dự án Firebase** (Project ID) và ai đang giữ quyền Owner trên Firebase Console.
2. **App đã lấy token FCM và gửi lên backend chưa?** Xem mục 3. Hiện DB không có token nào, nên nhiều khả năng app chưa gọi API này.
3. **App có đọc `pushEnabled` từ `GET /api/v1/system/app-config` không?** Nếu có, app chỉ nên xin quyền thông báo khi giá trị này là `true`.
4. **Nền tảng cần hỗ trợ:** Android, iOS, Web?
   - iOS cần thêm khóa APNs. Khóa này lấy từ tài khoản Apple Developer, rồi tải lên Firebase.
   - Web cần VAPID key của Firebase.

**Nếu chưa có dự án Firebase:** cần tạo một dự án miễn phí (gói Spark) trên https://console.firebase.google.com. Sau đó thêm app Android/iOS vào dự án và tích hợp FCM vào app. Backend dùng chung dự án đó.

## 3. Việc app cần làm (hợp đồng API đã có, không đổi)

- **Sau khi đăng nhập và mỗi lần Firebase cấp token mới:** gọi `PUT /api/v1/system/push-devices`, có `Authorization: Bearer <access token>`. Body:
  ```json
  { "token": "<FCM token>", "platform": "ANDROID", "appVersion": "1.0.0" }
  ```
  - `platform` là `ANDROID`, `IOS` hoặc `WEB`.
  - Thành công trả `204`.
  - Lỗi `400` có `code`:
    - `push.invalid_token`: token dài 20–1024 ký tự, không có khoảng trắng.
    - `push.invalid_platform`.
    - `push.invalid_version`: `appVersion` tối đa 50 ký tự.
- **Khi đăng xuất, trước khi xóa access token:** gọi `POST /api/v1/system/push-devices/unregister` với body `{ "token": "<FCM token>" }`. Trả `204`. Nếu bỏ bước này, máy vẫn nhận thông báo của tài khoản cũ.
- **Nội dung tin push nhận được:**
  - `notification.title` và `notification.body`.
  - `data` gồm `notificationId`, `type`, `actionUrl`, `applicationId`. Dùng `actionUrl` để mở đúng màn hình khi người dùng bấm vào thông báo.
- **Android:** tạo notification channel có id `wardmate_default`.
- Push chỉ là **bản sao** của thông báo trong app (IN_APP). Danh sách thông báo trong app vẫn là nguồn chính.

## 4. Việc chủ dự án làm sau khi có dự án Firebase (backend, không đổi code)

1. Mở Firebase Console, vào Project settings → Service accounts → Generate new private key, tải về file JSON. **Không gửi file này qua chat hoặc nhóm chat.**
2. Chủ dự án tự nhập vào Azure Cloud Shell. Thay `<...>` bằng giá trị lấy từ file JSON.
   ```
   az containerapp secret set -g rg-wardmate -n wardmate-analytics-system --secrets fcm-client-email="<client_email>" fcm-private-key="<private_key>"
   az containerapp update -g rg-wardmate -n wardmate-analytics-system --set-env-vars Push__Enabled=true Push__Fcm__ProjectId=<project_id> Push__Fcm__ClientEmail=secretref:fcm-client-email Push__Fcm__PrivateKey=secretref:fcm-private-key
   ```
3. Báo phiên Deploy để kiểm tra:
   - health của AnalyticsSystem;
   - `app-config` trả `pushEnabled: true`;
   - có thiết bị đăng ký trong `push_devices`;
   - trạng thái các lượt gửi kênh PUSH.

## 5. Cách kiểm thử sau khi bật (FE)

1. Đăng nhập app trên máy thật, cho phép nhận thông báo, rồi kiểm tra request `PUT /push-devices` trả `204`.
2. Dùng tài khoản khác tạo một sự kiện sinh thông báo cho tài khoản đó, ví dụ cán bộ chuyển trạng thái hồ sơ của công dân.
3. Kiểm tra máy nhận push trong khoảng 1 phút, và bấm vào thì mở đúng màn hình theo `actionUrl`.
4. Đăng xuất (app gọi `unregister`), tạo thông báo mới: máy **không** được nhận nữa.

Thông báo cũ hơn 1 ngày sẽ không được đẩy. Nếu người dùng không có thiết bị nào đăng ký, lượt gửi được ghi là `Suppressed`; đây không phải lỗi.

Tham chiếu: `docs/api-guide.md` (mục push-devices, app-config); `docs/system-constraints.md` (PUSH-01).
