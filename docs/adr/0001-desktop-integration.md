# ADR 0001 — Tích hợp Desktop: box là cửa sổ riêng neo trên lớp Desktop

- Trạng thái: Đã chấp nhận (kiểm chứng bằng PoC, xem `docs/poc-results.md`)
- Ngày: 2026-10-17

## Bối cảnh

Box phải nằm trên hình nền, không che cửa sổ ứng dụng, không lấy focus, không làm Explorer lỗi và
không để lại tiến trình khi thoát. Có hai cách cơ bản:

1. Cửa sổ của ứng dụng trở thành **con** (SetParent) của `Progman`/`WorkerW` thuộc tiến trình Explorer,
   hoặc inject DLL vào Explorer (cách Fences làm).
2. Cửa sổ **top-level** của chính ứng dụng, giữ ở vị trí z-order ngay trên cửa sổ Desktop.

Quan hệ parent/child hoặc owner/owned xuyên tiến trình khiến Windows gắn input queue của hai luồng
(tương đương `AttachThreadInput`): một bên treo kéo theo bên kia; Explorer khởi động lại sẽ hủy cửa sổ con
của ứng dụng. Inject DLL vào Explorer vi phạm yêu cầu "không dùng kỹ thuật thiếu kiểm soát".

## Quyết định

- Box là cửa sổ WPF top-level, `WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE`, `AllowsTransparency=True`.
- Vị trí z-order: ngay phía trên cửa sổ top-level chứa `SHELLDLL_DefView`
  (`Progman` trên Windows 11 24H2+, hoặc `WorkerW` trong bố cục cũ).
- `WM_WINDOWPOSCHANGING`: thêm `SWP_NOZORDER` cho mọi thay đổi z-order không do ứng dụng khởi tạo,
  để việc nhấp/kích hoạt không đưa box lên trên ứng dụng khác.
- `WM_MOUSEACTIVATE` → `MA_NOACTIVATE`.
- Phát hiện Desktop được đưa lên trên (Win+D) bằng `SetWinEventHook(EVENT_SYSTEM_FOREGROUND,
  WINEVENT_OUTOFCONTEXT)` rồi đặt lại z-order. Không polling.
- Khi Explorer khởi động lại (thông điệp `TaskbarCreated`), tìm lại cửa sổ Desktop, đặt lại z-order và icon khay.
- Nội dung box do ứng dụng tự vẽ; icon lấy từ Shell (`IShellItemImageFactory`); menu chuột phải là
  `IContextMenu` thật của Windows; mở file bằng `ShellExecuteEx`.
- Đọc vị trí icon Desktop (chỉ đọc) qua `IShellWindows` → `IShellBrowser` → `IFolderView` để nhận diện icon
  khi người dùng vẽ box. Không ghi vị trí icon của Explorer.

## Hệ quả

- (+) Explorer treo/khởi động lại không làm treo/hủy box. Không có mã chạy trong tiến trình Explorer.
- (+) Toàn quyền kiểm soát giao diện: thu gọn, cuộn, sắp xếp, kiểu riêng.
- (−) Box che icon Desktop nằm sau nó.
- (−) Không có tương tác bàn phím khi box chưa được kích hoạt (thiết kế chủ ý để không lấy focus).
- (−) "Vẽ box trên Desktop" thực hiện qua lớp phủ toàn màn hình mở từ khay/phím tắt, vì vẽ trực tiếp trên
  Desktop của Explorer cần hook chuột toàn cục.
