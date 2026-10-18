# Kết quả Proof of Concept (Giai đoạn B)

- Ngày: 2026-10-17
- Máy: Windows 11 Pro build 26300 x64, 1 màn hình 2560×1440 @ 100%
- Mã: `poc/SimpleFences.Poc` (dùng trực tiếp thư viện `src/SimpleFences.Shell` sẽ dùng cho MVP)
- Chạy: `SimpleFences.Poc.exe --out poc-output [--interactive]`

## Kết quả cuối: 27/27 PASS

| Kiểm tra | Kết quả |
|---|---|
| Tìm cửa sổ Desktop chứa `SHELLDLL_DefView` | PASS (Progman) |
| Hiện box không lấy focus (foreground giữ nguyên là VS Code) | PASS |
| `WS_EX_TOOLWINDOW \| WS_EX_NOACTIVATE` | PASS |
| Box nằm ngay trên Desktop, dưới mọi cửa sổ ứng dụng | PASS |
| Yêu cầu `HWND_TOP` từ bên ngoài bị chặn bởi `WM_WINDOWPOSCHANGING` | PASS |
| `WM_MOUSEACTIVATE` → `MA_NOACTIVATE` | PASS |
| Di chuyển/đổi kích thước theo pixel vật lý, WPF layout theo kịp, z-order giữ nguyên | PASS |
| Icon thật (exe, thư mục, shortcut, .txt) 48 px có alpha; mũi tên shortcut chuẩn | PASS |
| Tạo/đọc `.lnk` bằng `IShellLink` | PASS |
| Mở shortcut → chạy chương trình bằng `ShellExecuteEx` | PASS |
| Menu chuột phải thật (`IContextMenu`): 15–17 mục gồm cả extension bên thứ ba (WinRAR) | PASS |
| Menu cho nhiều mục cùng lúc | PASS |
| Đọc 52 icon Desktop + vị trí qua `IFolderView` (47 có đường dẫn file) | PASS |
| WinEvent hook out-of-context | PASS |
| Sau Win+D: box hiện trên Desktop đã được nâng lên | PASS (sau khi sửa, xem dưới) |
| Kéo thả OLE thật (`SHDoDragDrop` → box layered + NOACTIVATE) | PASS |
| File nguồn còn nguyên khi box trả `DROPEFFECT_NONE` | PASS |
| Tắt Show desktop: box về lớp Desktop, ứng dụng lại nằm trên box | PASS (sau khi sửa) |

Ảnh: `poc-output/box-render.png`, `poc-output/screen-after-show-desktop.png` (thư mục không đưa vào mã nguồn).

## Phát hiện và cách xử lý

1. **`HWND_BOTTOM` trên build 26300 vẫn giữ box trên Progman** (Windows đặc cách cửa sổ shell), dù Progman
   không ở đáy tuyệt đối của z-order. Vẫn giữ cách "neo ngay trên cửa sổ chứa `SHELLDLL_DefView`" vì nó
   đúng cả với bố cục WorkerW cũ, nơi icon nằm trong một `WorkerW` không phải cửa sổ shell.

2. **Lỗi thật ở lần chạy đầu (4 FAIL):** khi Win+D, Explorer nâng Progman lên *sau* sự kiện
   `EVENT_SYSTEM_FOREGROUND`. Đặt lại z-order ngay trong sự kiện là quá sớm:
   - box bị Desktop che sau Win+D;
   - khi tắt Show desktop, box bị kẹt **trên** một số cửa sổ ứng dụng (vi phạm yêu cầu không che ứng dụng).

   **Sửa:** `DesktopLayerKeeper` kiểm tra lại vị trí trong 1,2 giây sau mỗi sự kiện foreground
   (timer Win32 100 ms, tự dừng; không có polling khi không có sự kiện). Lần chạy sau: 27/27 PASS,
   số lần phải neo lại = 3.

3. **Sự cố trong lúc kiểm thử:** ở lần chạy lỗi, file thử `Kéo thả thử.txt` (4 byte, do PoC tạo) bị thả
   xuống Desktop thật vì box đang bị che. File đã được xác minh nội dung và xóa ngay. PoC giờ chỉ nhả chuột khi
   `WindowFromPoint` tại điểm thả đúng là box; nếu không thì nhấn Esc để hủy thao tác kéo.

   Bài học cho MVP: kiểm tra tự động có thao tác chuột thật phải luôn có chốt an toàn như vậy.

## Kết luận

Kiến trúc ADR 0001 khả thi trên Windows 11 24H2+: box ở lớp Desktop, không lấy focus, không che ứng dụng,
sống sót qua Win+D, nhận kéo thả OLE thật, dùng icon/menu/mở file thật của Windows, không chạy mã trong Explorer.

Chưa kiểm chứng được trong PoC (ghi trong `docs/test-report.md`): Windows 10, bố cục WorkerW cũ,
Explorer khởi động lại, sleep/wake, nhiều màn hình/DPI khác nhau.
