# SimpleFences — Kiến trúc

Tài liệu này ghi lại kết quả khảo sát (Giai đoạn A), quyết định kỹ thuật và các giới hạn đã biết.
Các quyết định chi tiết nằm trong `docs/adr/`. Kết quả PoC nằm trong `docs/poc-results.md`.
Kết quả kiểm thử và số đo hiệu năng nằm trong `docs/test-report.md`; hướng dẫn sử dụng trong `README.md`.

> Cập nhật sau PoC: việc neo z-order sau mỗi sự kiện foreground được thực hiện bởi `DesktopLayerKeeper`
> (kiểm tra lại trong 1,2 giây rồi dừng), vì Explorer nâng/hạ Desktop *sau* sự kiện foreground.

## 1. Môi trường khảo sát

| Hạng mục | Giá trị |
|---|---|
| Hệ điều hành | Windows 11 Pro, build 26300 (x64) |
| .NET SDK | 10.0.402 (kèm 8.0.426) |
| Runtime | Microsoft.WindowsDesktop.App 10.0.13 |
| Thư mục dự án ban đầu | Trống |

Cấu trúc cửa sổ Desktop đo được trên máy này (chỉ đọc, bằng `EnumWindows`):

- `Progman` (cũng là `GetShellWindow()`) là cửa sổ top-level hiển thị, phủ toàn màn hình, có
  `WS_EX_TOOLWINDOW | WS_EX_NOREDIRECTIONBITMAP`, và **chứa trực tiếp** `SHELLDLL_DefView`
  (danh sách icon). Đây là bố cục mới từ Windows 11 24H2.
- Không có `WorkerW` nào chứa `SHELLDLL_DefView`. Trên Windows 10 và Windows 11 trước 24H2,
  khi một ứng dụng hình nền động gửi thông điệp `0x052C`, Explorer tách icon sang một `WorkerW`
  riêng — kiến trúc phải xử lý được cả hai bố cục.
- `Progman` **không** nằm ở đáy tuyệt đối của z-order: có hơn 70 cửa sổ ẩn nằm dưới nó.
  Vì vậy không giả định rằng `HWND_BOTTOM` luôn đặt cửa sổ ngay trên Desktop; PoC kiểm chứng điều này.

## 2. Hai phương án tích hợp Desktop

### Phương án A — Làm việc trực tiếp với icon Desktop gốc

Box chỉ là khung trang trí; icon vẫn do `SysListView32` của Explorer vẽ. Ứng dụng đọc/đặt vị trí icon
qua COM `IFolderView` (API có tài liệu) để "gom" icon vào trong khung.

| Ưu điểm | Nhược điểm |
|---|---|
| File không đổi đường dẫn | Khung phải nằm **dưới** icon, tức là làm con của `WorkerW`/`Progman` của tiến trình Explorer (SetParent xuyên tiến trình) — input queue bị gắn với Explorer; Explorer treo thì ứng dụng treo và ngược lại; Explorer khởi động lại thì cửa sổ con bị hủy |
| Kéo thả, chuột phải là của Explorer | Bố cục bị xáo trộn khi bật *Auto arrange*, *Align to grid*, đổi độ phân giải hoặc DPI |
| | Không thể cuộn nội dung box, không thể thu gọn box (không có API ẩn từng icon) |
| | Muốn giống Fences thật phải inject DLL vào `explorer.exe` — trái với yêu cầu an toàn |

### Phương án B — Box tự hiển thị nội dung

Mỗi box là cửa sổ riêng của SimpleFences, tự vẽ icon (lấy từ Windows Shell), tự xử lý nhấp đúp,
kéo thả, và gọi **menu chuột phải thật của Windows** (`IContextMenu`).

| Ưu điểm | Nhược điểm |
|---|---|
| Không chạm vào tiến trình Explorer; Explorer khởi động lại không ảnh hưởng box | Để tránh hiển thị trùng (icon vừa trên Desktop vừa trong box), mục Desktop phải được **di chuyển** vào thư mục do ứng dụng quản lý — đường dẫn file thay đổi |
| Cuộn, thu gọn, sắp xếp, kiểu hiển thị riêng từng box đều làm được | Box nằm trên lớp Desktop nên che các icon Desktop nằm phía sau nó |
| Cập nhật theo sự kiện file system, không cần quét | Phải tự xây kéo thả, đổi tên, chọn mục |

### Quyết định

**Chọn Phương án B**, đồng thời dùng phần *chỉ đọc* của Phương án A (`IFolderView`) để nhận diện các
icon nằm trong vùng người dùng vẽ khi tạo box. Chi tiết: `docs/adr/0001-desktop-integration.md`.

Lý do chính: Phương án A không thể đáp ứng đồng thời "không làm Explorer lỗi", "không dùng kỹ thuật
thiếu kiểm soát" và các tính năng MVP (thu gọn, cuộn, kiểu hiển thị riêng) nếu không inject vào Explorer.

## 3. Lớp cửa sổ của box

- Cửa sổ WPF top-level, `WindowStyle=None`, `AllowsTransparency=True` (per-pixel alpha).
- Thêm `WS_EX_TOOLWINDOW` (không có trên taskbar, Alt+Tab, Task View) và `WS_EX_NOACTIVATE`
  (nhấp vào box không lấy focus); `WM_MOUSEACTIVATE` trả về `MA_NOACTIVATE`.
- **Neo z-order ngay phía trên cửa sổ chứa `SHELLDLL_DefView`** (Progman hoặc WorkerW). Mọi thay đổi
  z-order không do ứng dụng khởi tạo bị chặn trong `WM_WINDOWPOSCHANGING` (thêm `SWP_NOZORDER`).
- Khi Desktop được đưa lên trên (Win+D, nút Show desktop), một WinEvent hook **out-of-context**
  (`EVENT_SYSTEM_FOREGROUND`) phát hiện và đặt lại box ngay trên cửa sổ Desktop. Khi người dùng
  chuyển sang ứng dụng khác, box về lại lớp Desktop. Hook out-of-context không nạp DLL vào tiến trình khác
  và được gỡ khi thoát.
- **Không** dùng `SetParent`/owner xuyên tiến trình, **không** inject DLL, **không** dùng hook chuột/bàn phím
  toàn cục.
- Đổi tên (cần bàn phím): tạm bỏ `WS_EX_NOACTIVATE`, kích hoạt cửa sổ, nhập xong thì trả lại.

## 4. Mô hình dữ liệu và an toàn file

Xem `docs/adr/0002-box-folder-storage.md`.

- Mỗi box tương ứng một thư mục thật: `<Desktop>\SimpleFences\Box_<id>\` (thư mục gốc có thuộc tính *Hidden*
  và file `ĐỌC TÔI - SimpleFences.txt` giải thích).
  - Nằm trong Desktop ⇒ **cùng ổ đĩa** ⇒ di chuyển là thao tác đổi tên nguyên tử, không có trạng thái copy dở dang.
  - Nằm trong phạm vi đồng bộ/sao lưu của Desktop (ví dụ OneDrive) như trước.
- Kéo mục **từ Desktop** vào box: di chuyển (đổi tên) vào thư mục box. Không ghi đè: trùng tên ⇒ đặt tên
  `Tên (2).ext` theo kiểu Explorer.
- Kéo mục **từ nơi khác** (ổ khác, thư mục khác, Public Desktop): tạo shortcut `.lnk` trong box, file gốc giữ nguyên.
- Kéo mục từ box ra Desktop/Explorer: Explorer thực hiện di chuyển; box cập nhật qua `FileSystemWatcher`.
- Xóa box: xem trước danh sách, xác nhận, đưa toàn bộ nội dung về Desktop, rồi mới xóa thư mục rỗng.
  Không bao giờ xóa file.
- *Restore All Items to Desktop*: xem trước nguồn → đích (kèm tên mới nếu trùng), xác nhận, thực hiện, báo lỗi
  từng mục (file đang mở, thiếu quyền, không còn tồn tại).
- Thư mục box không thuộc box nào (do cấu hình hỏng/mất) được phát hiện khi khởi động và hiển thị thành
  box "Khôi phục", không để file bị "ẩn".
- Mọi thao tác di chuyển được ghi vào nhật ký `moves.log` (JSON Lines, có giới hạn dung lượng).

## 5. Lưu cấu hình

Xem `docs/adr/0003-config-persistence.md`.

- `%LOCALAPPDATA%\SimpleFences\config.json` (vị trí box là dữ liệu riêng từng máy nên không dùng Roaming).
- Ghi nguyên tử: ghi `config.json.tmp` + flush xuống đĩa ⇒ `File.Replace` (giữ bản trước làm `config.json.bak`).
- Đọc: `config.json` → `config.json.bak` → mặc định; file hỏng được đổi tên `config.corrupt-<thời gian>.json`
  để không mất bằng chứng và người dùng được thông báo.
- Có `schemaVersion` và chuỗi migration trên `JsonNode`; file từ phiên bản mới hơn không bị ghi đè.
- Lưu có debounce (~600 ms) và lưu ngay khi thoát.
- Snapshot: `%LOCALAPPDATA%\SimpleFences\snapshots\*.json`. Khôi phục snapshot chỉ đổi bố cục/kiểu,
  **không di chuyển file**; trước khi khôi phục tự tạo snapshot "trước khi khôi phục" để hoàn tác.

## 6. Cấu trúc dự án

| Project | Target | Vai trò |
|---|---|---|
| `SimpleFences.Core` | `net10.0` | Model, quy tắc bố cục (kẹp vào màn hình, bắt dính), sắp xếp, lập kế hoạch & thực hiện di chuyển file an toàn, log chẩn đoán |
| `SimpleFences.Storage` | `net10.0` | JSON (source-generated), ghi nguyên tử, migration, snapshot, import/export, nhật ký di chuyển |
| `SimpleFences.Shell` | `net10.0-windows` | P/Invoke & COM: icon, mở file, menu chuột phải, shortcut, đọc icon Desktop, z-order, WinEvent, tray, hotkey, registry khởi động |
| `SimpleFences.App` | `net10.0-windows` (WPF) | Cửa sổ, ViewModel (MVVM), điều phối |
| `SimpleFences.Tests` | `net10.0-windows` | xUnit cho Core/Storage/Shell |
| `poc/SimpleFences.Poc` | `net10.0-windows` (WPF) | PoC tự động kiểm chứng lớp cửa sổ & Shell |

Core và Storage không phụ thuộc Windows nên kiểm thử nhanh, độc lập. Shell không phụ thuộc WPF
(trả về mảng pixel BGRA thay vì `BitmapSource`), nên có thể dùng lại nếu thay giao diện.

Thư viện ngoài: chỉ **CommunityToolkit.Mvvm** (của .NET Foundation, nhỏ, sinh mã lúc build) cho
`ObservableObject`/`RelayCommand`. Giao diện Settings dùng **Fluent theme có sẵn trong WPF .NET 9+**
(`ThemeMode`) — không thêm thư viện UI.

## 7. Hiệu năng

- Không có vòng lặp quét: cập nhật nội dung bằng `FileSystemWatcher` + debounce theo từng box; z-order
  bằng sự kiện foreground.
- Icon lấy trên một luồng STA nền (`IShellItemImageFactory`), có cache LRU giới hạn, bitmap được `Freeze()`.
- Một tiến trình duy nhất (Mutex `Local\` + named pipe `CurrentUserOnly` để chuyển lệnh từ lần chạy thứ hai).
- Thoát: hủy watcher, hook, hotkey, tray, luồng icon, pipe; lưu cấu hình đồng bộ.
- Số đo RAM/CPU/thời gian khởi động thực tế ghi trong `docs/test-report.md` (bản phát hành: khởi động
  0,58 s, CPU nhàn rỗi 0 ms/60 s sau giai đoạn khởi động, ~68 MB bộ nhớ riêng).

## 7b. Kiểm thử không xâm phạm

- `SIMPLEFENCES_SANDBOX=<thư mục>`: dữ liệu và "Desktop" nằm trong thư mục đó, không ghi registry.
- `--render-ui <thư mục>`: render box, mọi trang Settings và hộp thoại ra PNG ngoài màn hình, không kích hoạt cửa sổ.
- `--exit` / `--toggle` qua named pipe cho phép script kiểm thử điều khiển bản đang chạy.

## 8. Rủi ro và giới hạn

| Rủi ro | Biện pháp / trạng thái |
|---|---|
| Đường dẫn file Desktop thay đổi khi vào box | Thông báo rõ ở lần chạy đầu và trong Settings; *Restore All*; nhật ký di chuyển; mục từ nơi khác chỉ tạo shortcut |
| Box che icon Desktop phía sau | Ghi rõ trong tài liệu; khi vẽ box có danh sách xác nhận đưa các icon trong vùng vào box |
| Shell extension bên thứ ba (menu chuột phải, icon handler) chạy trong tiến trình | Bắt lỗi COM; giống rủi ro của mọi trình quản lý file |
| Win+D/Show desktop | Xử lý bằng WinEvent; kiểm chứng trong PoC |
| Chạy với quyền Admin trong khi Explorer chạy quyền thường | UIPI chặn kéo thả từ Explorer ⇒ phát hiện và cảnh báo; manifest `asInvoker` |
| Nhiều màn hình / DPI | Per-Monitor V2; vị trí lưu theo pixel vật lý; box ngoài vùng hiển thị được kẹp vào màn hình gần nhất mà không ghi đè vị trí đã lưu |
| Đổi tỉ lệ hiển thị (100% → 150%) | Box giữ kích thước vật lý; nội dung được WPF scale. Ghi nhận là giới hạn |
| Public Desktop (`C:\Users\Public\Desktop`) cần quyền Admin để di chuyển | Tự động tạo shortcut thay vì di chuyển |
| Windows 10 | Chưa có máy/VM để kiểm thử; mã xử lý cả bố cục WorkerW cũ |

## 9. Kế hoạch kiểm thử

- Unit test (xUnit): sắp xếp tự nhiên, bố cục/kẹp/bắt dính, kiểu box, validator, ghi nguyên tử, khôi phục từ
  bản sao, migration, snapshot, di chuyển file (trùng tên, không ghi đè, file khóa, không tồn tại, khác ổ),
  Restore All, phát hiện thư mục mồ côi, khóa chuỗi bản địa hóa.
- Integration test trên Windows: tạo shortcut thật, lấy icon thật, liệt kê menu chuột phải, đọc icon Desktop.
- PoC tự động: z-order, không lấy focus, Win+D, mở shortcut, menu chuột phải.
- Kịch bản thủ công (không tự động hóa an toàn được trên máy người dùng: khởi động lại Explorer, sleep/wake,
  đổi độ phân giải/DPI) được liệt kê trong `docs/test-report.md`.
