# Tiến độ nâng cấp Qesktop Easy

Trạng thái dùng trong tài liệu này:

- **Tested**: đã cài đặt và đã kiểm chứng (unit/integration test, chạy thật trong sandbox, đo đạc hoặc ảnh render).
- **Implemented**: đã cài đặt, có test cho phần logic, nhưng chưa chạy thử end-to-end bằng thao tác thật.
- **Partially Supported**: chỉ một phần hoạt động; giới hạn ghi ở cột ghi chú.
- **Not Implemented**: chưa làm.

## Phase 0 — Tách bản và đổi tên (2026-10-18)

- Mã nguồn chép từ bản cá nhân (Ngăn Nắp 0.2.1) sang thư mục riêng `D:\AI\Claude\QesktopEasy`; bản cá nhân không bị thay đổi.
- Định danh riêng để hai app chạy song song không đụng nhau: `QesktopEasy.exe`, `%LOCALAPPDATA%\QesktopEasy`, `Desktop\Qesktop Easy`, mutex/pipe/tác vụ khởi động/registry `QesktopEasy`, biến sandbox `QESKTOP_SANDBOX`, phiên bản 0.9.0, icon mới.
- Gỡ toàn bộ phần chuyển dữ liệu và dừng bản cũ (SimpleFences/Ngăn Nắp): Qesktop Easy không bao giờ đụng tới dữ liệu hay tiến trình của bản cá nhân.
- Build sạch, 181/181 test.

## Phase 1 — Audit & hiệu năng (2026-10-18)

**Audit:** [`docs/audit.md`](audit.md): kiến trúc, mức kiểm chứng từng chức năng (kèm bằng chứng dùng thật từ log), rủi ro kỹ thuật, kế hoạch module.

**Graphics Presets** (module mới):

| File | Vai trò |
|---|---|
| `Core/Graphics/GraphicsPolicy.cs` | Mức Low/Medium/High, tùy chọn giảm hiệu ứng, chính sách quyết định hiệu ứng thực tế (thuần logic), đề xuất theo phần cứng |
| `Core/Graphics/WallpaperLayout.cs` | Tính vị trí ảnh nền như Windows (Center/Tile/Stretch/Fit/Fill/Span) |
| `Shell/SystemVisuals.cs` | Đọc hiệu ứng trong suốt/hoạt ảnh của Windows, pin, RAM, ảnh nền từng màn hình (IDesktopWallpaper), bo góc DWM |
| `App/Infrastructure/FrostedBackdrop.cs` | Nền kính mờ: ảnh nền thu nhỏ 1/6 và làm mờ một lần, box chỉ dịch khung nhìn |
| `App/Views/BoxWindow.*`, `BoxView.*` | Cửa sổ thường (Low) hoặc layered (Medium/High); bóng ngoài lưu bitmap; hover/mở box có hoạt ảnh theo mức |
| `App/Services/AppController.cs`, `BoxCoordinator.cs` | Tính lại hiệu ứng khi đổi cài đặt, cắm/rút sạc, đổi hiệu ứng Windows, ảnh nền, màn hình (chỉ qua sự kiện) |
| `App/Views/Settings/AppearancePage.xaml` | Chọn mức, mô tả dễ hiểu, trạng thái đang dùng, "Dùng cài đặt đề xuất", mục "Tùy chỉnh hiệu năng" |
| `App/Infrastructure/GraphicsBenchmark.cs` | Lệnh nội bộ `--bench-graphics` đo CPU mỗi lần vẽ lại |

**Kiểm thử:** 201/201 test (thêm 20: chính sách 3 mức, pin, giảm hiệu ứng, tùy chọn Windows, đề xuất phần cứng, bố trí ảnh nền, thuật toán làm mờ, chuỗi hiển thị đủ cả hai ngôn ngữ). Ảnh so sánh 3 mức: `graphics-presets.png` (render).

**Đo** (bản Release tự chứa, sandbox, 4 box × 10 mục, CPU 16 luồng, 2560×1440):

| Mức | Bề mặt thực tế | RAM (private working set) | Private bytes | CPU nhàn rỗi 30 s | GDI |
|---|---|---|---|---|---|
| Low | Solid (cửa sổ thường) | 47,3 MB | 114 MB | 31 ms | 77 |
| Medium | Translucent (layered) | 49,7 MB | 95 MB | 0 ms | 97 |
| High | Frosted (ảnh nền 427×240 px, ~0,4 MB) | 52,7 MB | 98,5 MB | 0 ms | 99 |

- CPU mỗi lần vẽ lại (`--bench-graphics`, có khởi động trước, 2 vòng): 1,8–4,5 ms ở cả ba mức; **trên máy phát triển nhiễu đo lớn hơn chênh lệch giữa các mức**. Khác biệt chắc chắn là số khung hình mỗi thao tác: Low 1 khung (không hoạt ảnh), Medium ~6–8, High ~9–12. Lợi ích "không chép khung hình GPU → CPU" của Low cần đo lại trên máy GPU tích hợp yếu.
- Khi đứng yên, cả ba mức gần như không tốn CPU: hiệu ứng không chạy liên tục.

**Lỗi phát hiện trong phase:** script đo của nhà phát triển truyền JSON qua `powershell -Command` lồng nhau làm hỏng cấu hình sandbox; app cách ly đúng tệp hỏng, khôi phục box từ thư mục, nhưng hiện cửa sổ chào mừng. Đã sửa script (kiểm tra JSON trước khi chạy).

## Phase 2 — Trải nghiệm cốt lõi (2026-10-18)

**Module/tệp mới hoặc thay đổi:**

| Tệp | Vai trò |
|---|---|
| `Views/OnboardingWindow.*` | Hướng dẫn ban đầu 5 bước (giới thiệu + ngôn ngữ, mức đồ họa có đánh dấu "Đề xuất cho máy này", màu box, box mẫu, cách dùng + khởi động cùng Windows/menu chuột phải). Bước nào cũng có **Bỏ qua**; đóng cửa sổ = Bỏ qua (giữ đúng những gì đang hiển thị). Đổi ngôn ngữ ở bước 1 → mở lại hướng dẫn bằng ngôn ngữ mới. Xem lại được từ Cài đặt → Khởi động (khi đó không chọn sẵn box mẫu để tránh trùng). |
| `Core/Geometry/LayoutMath.StarterPositions` | Box mẫu xếp hàng ngang từ góc trên-phải (Windows xếp icon từ góc trên-trái nên không che icon), xuống hàng khi đầy, luôn nằm trong vùng làm việc. |
| `Views/QuickActionsWindow.*` | Bảng Thao tác nhanh gần khay hệ thống: Box mới, Vẽ box, Ẩn/Hiện box, Lưu bố cục, Thư mục box, Cài đặt. Esc / bấm ra ngoài để đóng; thao tác chạy sau khi bảng đóng. Mở bằng: bấm trái biểu tượng khay, mục "Thao tác nhanh" trong menu khay, phím tắt (mặc định Ctrl+Alt+Q), `QesktopEasy.exe --quick-actions`. Bấm khay lần nữa thì đóng (không nhấp nháy mở lại). |
| `Core/Models/Shortcuts.cs`, `Services/HotkeyService.cs` | Mỗi thao tác một phím tắt riêng (RegisterHotKey, không hook bàn phím). Kiểm tra xung đột trước khi đăng ký: trùng phím tắt khác của app (bị từ chối), Windows dùng (Alt+F4, Alt+Fn…), phím Windows, phím ứng dụng hay dùng (Ctrl+chữ, Alt+chữ, Shift+phím); Windows báo phím đã bị app khác giữ → hiện "đang được ứng dụng khác sử dụng". Cấu hình có 2 thao tác trùng phím → thao tác đầu giữ, thao tác sau về mặc định hoặc tắt. **Bản chạy sandbox không bao giờ đăng ký phím tắt toàn cục.** |
| `ViewModels/SettingsViewModel.cs`, `Views/Settings/*` | Cài đặt 2 cấp. **Cơ bản:** Giao diện (ngôn ngữ, mức đồ họa, xem trước, chủ đề, màu, kích thước biểu tượng), Hộp và biểu tượng, Phím tắt, Khởi động (khởi động cùng Windows, giải thích chạy nền, xem lại hướng dẫn), Sao lưu. **Nâng cao** (chỉ hiện khi bật "Hiện cài đặt nâng cao", ghi nhớ): Hiệu năng (hiệu ứng đang dùng, cấu hình máy + mức đề xuất, RAM/CPU app đang dùng — đọc khi mở trang hoặc bấm Làm mới, không có timer), Tích hợp Desktop (ẩn hoàn toàn, Desktop dùng chung, hiện lại biểu tượng, menu chuột phải), Chẩn đoán (phiên bản, Windows, sao chép thông tin chẩn đoán không chứa tên tệp/thư mục/người dùng, mở thư mục nhật ký), Lưu trữ dữ liệu (đường dẫn thư mục, đặt lại toàn bộ). Đường dẫn chỉ xuất hiện ở trang nâng cao. `SettingCard` gom dòng cài đặt dùng chung. |
| `Storage/ConfigExchange.cs`, `AtomicFile.WriteAllBytes` | Sao lưu dạng `.qebackup` (zip: `manifest.json` + `config.json`, chừa chỗ cho ghi chú/nhắc hẹn ở Phase 3). Nhập nhận cả `.qebackup` lẫn `.json` cũ. Từ chối tệp không phải bản sao lưu, hỏng, của phiên bản mới hơn; giới hạn kích thước từng phần (chống zip phình); bỏ qua mục lồng thư mục (`../x.json`). |
| `Services/BackupService.cs` | Xuất `.qebackup`; nhập/đặt lại nay chép cả mức đồ họa, phím Thao tác nhanh, tùy chọn hiện cài đặt nâng cao (trước đây bị sót mức đồ họa). |
| Thông báo lỗi | Bỏ mọi chỗ hiện nội dung exception cho người dùng (xuất/nhập, snapshot, lưu cấu hình, khởi động lỗi) → câu dễ hiểu; chi tiết chỉ ghi vào nhật ký. |
| Khay hệ thống | Bấm trái → Thao tác nhanh; menu: Ẩn/Hiện box, Thao tác nhanh, Box mới, Vẽ box, snapshot, Đưa tất cả về Desktop, Thư mục box, Cài đặt, Thoát. |
| Chuỗi giao diện | Thêm ~110 chuỗi, đủ cả tiếng Việt và tiếng Anh (459 khóa mỗi ngôn ngữ, test kiểm tra khớp khóa và placeholder); bỏ chuỗi không còn dùng. |

**Kiểm thử:** 244/244 test (thêm 43: xung đột phím tắt 18 trường hợp, mặc định/đọc-ghi phím tắt, sửa cấu hình phím tắt sai/trùng, vị trí box mẫu, gói sao lưu ghi-đọc/từ chối 5 loại tệp xấu/bỏ mục lạ, điều hướng Cài đặt, lệnh `--quick-actions`, luồng onboarding Tiếp/Quay lại/Bỏ qua/đề xuất/đổi ngôn ngữ, khóa chuỗi động cho mọi giá trị enum). Render ngoài màn hình toàn bộ trang Cài đặt, 5 bước onboarding, bảng Thao tác nhanh ở cả hai ngôn ngữ.

**Đo** (bản Release tự chứa, sandbox, 4 box × 10 mục, cùng điều kiện Phase 1):

| Mức | RAM (private working set) | Private bytes | CPU nhàn rỗi 30 s | GDI | Khởi động |
|---|---|---|---|---|---|
| Low | 46,7 MB | 115 MB | 16 ms | 77 | 1,0 s |
| Medium | 49,6 MB | 95 MB | 0 ms | 97 | 0,7 s |
| High | 52,8 MB | 98,5 MB | 0 ms | 99 | 0,7 s |

Không đổi so với Phase 1: các phần mới (Cài đặt, Thao tác nhanh, Onboarding) chỉ được tạo khi mở và được giải phóng khi đóng; phím tắt là RegisterHotKey nên không tốn CPU khi chờ.

**Giới hạn còn lại của phase:** chưa thử bằng thao tác chuột/bàn phím thật (bấm khay, nhấn phím tắt, đi qua onboarding trên màn hình) vì máy đang được dùng để chơi game — các phần này đã kiểm chứng bằng unit test của ViewModel, render và chạy sandbox. Kích hoạt bảng Thao tác nhanh khi bấm khay dựa trên quyền foreground Windows cấp cho biểu tượng khay; cần xác nhận bằng một lần bấm thật.

## Phase 3 — Widget (2026-10-18)

**Module/tệp mới hoặc thay đổi:**

| Tệp | Vai trò |
|---|---|
| `Core/Widgets/WidgetModel.cs`, `Notes.cs`, `Reminders.cs` | Model widget (đồng hồ, thời tiết, ghi chú, nhắc hẹn), kích thước mặc định/tối thiểu, ghi chú (6 màu, tối đa 20.000 ký tự), lịch nhắc hẹn thuần logic: lặp Không/Hằng ngày/Ngày làm việc/Hằng tuần/Hằng tháng, "bị lỡ" khi trễ hơn 2 phút, lần kế tiếp, nhắc nhanh 15 phút/1 giờ/tối nay/ngày mai |
| `Core/Weather/MetForecast.cs`, `WeatherPlaces.cs` | Đọc JSON *Locationforecast 2.0 compact* của MET Norway (bước hiện tại + thấp/cao 24 giờ), tọa độ làm tròn 2 chữ số; ~120 địa điểm (Việt Nam trước), tìm không dấu |
| `Storage/DocumentStore.cs` | `notes.json`, `reminders.json`, `weather-cache.json`, `suggestions.json`: ghi nguyên tử + `.bak`, tệp hỏng được đổi tên `.damaged-<thời gian>` rồi đọc bản `.bak` |
| `Services/WidgetDataService.cs`, `ReminderService.cs`, `WeatherService.cs`, `WidgetCoordinator.cs` | Lưu ghi chú sau 800 ms ngừng gõ; nhắc hẹn: **một** timer tới lần đến hạn kế tiếp (tối đa 1 giờ), kiểm tra lại khi khởi động/thức dậy/đổi giờ; thời tiết: 30 phút/lần (90 phút ở chế độ laptop), tôn trọng `Expires`, `If-Modified-Since`, lệch ngẫu nhiên, không gửi gì trước khi chọn địa điểm; đồng hồ: một timer tới đúng phút/giây kế tiếp |
| `Views/WidgetWindow.*`, `PlacePickerWindow.*`, `ReminderEditorWindow.*`, `Settings/WidgetsPage.xaml` | Cửa sổ widget nằm trên lớp Desktop như box (không chiếm focus, chỉ nhận bàn phím khi gõ ghi chú), chọn địa điểm, sửa nhắc hẹn, trang Cài đặt → Widget |
| Sao lưu | `.qebackup` có thêm `notes.json` và `reminders.json` |

**Lựa chọn nguồn thời tiết:** Open-Meteo bản miễn phí chỉ cho mục đích phi thương mại → dùng **MET Norway** (CC BY 4.0 / NLOD, cho phép thương mại kèm ghi nguồn). User-Agent `QesktopEasy/<phiên bản> (https://github.com/giaquocb25/QesktopEasy)` — trang GitHub của dự án là thông tin liên hệ theo điều khoản MET.

**Đo/kiểm chứng (sandbox):** 4 box + 4 widget: RAM riêng 48,4–51,2 MB, CPU nhàn rỗi 0 ms. Một nhắc hẹn đã quá hạn được báo **một lần** khi khởi động; một nhắc hẹn đến hạn trong lúc chạy được báo đúng giờ (thông báo trong sandbox ghi vào log). Thời tiết lấy thật từ MET: thân phản hồi ~40 KB, tệp đệm 63 KB, không gọi lại trước thời điểm `Expires`.

## Phase 4 — Tự động hóa (2026-10-18)

| Tệp | Vai trò |
|---|---|
| `Core/Automation/ItemClassifier.cs` | Phân loại cục bộ theo tên/đuôi/đích lối tắt: Công việc, Văn phòng, Lập trình, Game, Liên lạc, Tiện ích, Khác (không AI trực tuyến, không quét ổ đĩa) |
| `Core/Automation/SuggestionLog.cs`, `Services/SuggestionService.cs`, `Views/SuggestionWindow.*` | Theo dõi **chỉ cấp trên cùng của Desktop**, chờ 2,5 s, chỉ mục mới tạo < 3 phút, bỏ qua mục do chính app đặt; mỗi mục (đường dẫn + thời điểm tạo) chỉ được hỏi **một lần**; không hỏi khi đang chơi game toàn màn hình/trình chiếu (`SHQueryUserNotificationState`) hoặc chế độ tập trung; cửa sổ gợi ý không chiếm focus, tự đóng sau 20 s |
| `Core/Automation/CleanupPlanner.cs`, `Services/CleanupService.cs`, `Views/CleanupPreviewWindow.*` | Dọn Desktop: nhóm theo loại, xem trước và bỏ chọn từng mục, **không di chuyển tệp** (ẩn biểu tượng + lối tắt trong box), một lần Hoàn tác |
| `Core/Automation/LauncherSearch.cs`, `Views/LauncherWindow.*` | Tìm nhanh Ctrl+Alt+Space: box, Desktop, menu Start (đệm 10 phút); xếp hạng trùng khớp/tiền tố/đầu từ/chứa/chữ cái đầu |
| `Core/Automation/Profiles.cs`, `Services/AutomationService.cs` | Profile Công việc/Học tập/Cá nhân/tự tạo (vị trí, thu gọn, ẩn của từng box và widget); chế độ tập trung 25/50/90 phút/đến khi tắt; chế độ laptop Tự động/Bật/Tắt |
| `Shortcuts.cs`, `HotkeyService.cs` | Phím Space cho Tìm nhanh; Alt+Space bị từ chối (menu hệ thống), Ctrl/Shift+Space cảnh báo |

**Kiểm chứng:** bật chế độ laptop → mức Medium chuyển thành cửa sổ đặc, tắt hoạt ảnh (log). Đường gợi ý chạy trong sandbox: tệp mới được phát hiện nhưng **bị bỏ qua vì người dùng đang bận** (máy đang chạy game toàn màn hình) — đúng thiết kế; nhánh hiện lời gợi ý trên màn hình cần xác nhận khi không chơi game. 357/357 test cuối phase.

## Phase 5 — Chụp & quay màn hình (2026-10-18)

| Tệp | Vai trò |
|---|---|
| `src/SimpleFences.Capture` (dự án mới) | `CaptureInterop` (GraphicsCaptureItem cho cửa sổ/màn hình, thiết bị D3D11 phần cứng → WARP), `ScreenCapture` (PNG/JPEG, cắt vùng, không bao giờ ghi đè), `ScreenRecorder` (WGC → MediaStreamSource → MediaTranscoder H.264/MP4, không âm thanh, giới hạn theo đồng hồ thật, bỏ khung vượt fps, **lặp lại khung cuối mỗi 200 ms khi màn hình đứng yên** để video giữ đúng độ dài, báo `EncoderUnavailableException` khi không có bộ mã hóa) |
| `Core/Capture/CaptureMath.cs` | Chọn màn hình chứa phần lớn vùng chọn, cắt vùng theo tọa độ màn hình, tên tệp theo thời gian/đánh số không trùng, giới hạn 30 s/1/2/3 phút, fps 15/30 |
| `Services/CaptureService.cs` | Chụp vùng (lớp phủ, Enter = cả màn hình), cả màn hình, từng màn hình, cửa sổ đang dùng (nhớ cửa sổ trước khi mở menu khay); chép clipboard; thông báo bấm được để mở thư mục; quay: hỏi màn hình/thời lượng/con trỏ → đếm ngược 3 s → thanh đỏ → tự dừng; giải phóng tài nguyên kể cả khi lỗi hoặc khi thoát app giữa chừng |
| `Views/RecordingOptionsWindow.*`, `RecordingIndicatorWindow.*` | Hộp thoại quay; thanh đỏ luôn trên cùng, không chiếm focus, **bị loại khỏi video** (`WDA_EXCLUDEFROMCAPTURE`) |
| `Shell/CaptureWindows.cs`, `TrayIcon` | Loại cửa sổ khỏi ảnh chụp; nhận biết cửa sổ ứng dụng; bấm thông báo → mở tệp |
| Cài đặt | Trang cơ bản **Chụp & quay màn hình** (thư mục, PNG/JPEG, clipboard, tên theo thời gian, thời lượng mặc định, con trỏ); trang nâng cao **Thử nghiệm** (fps, bộ mã hóa phần cứng, nút kiểm tra bộ mã hóa); phím tắt chụp/quay (mặc định tắt); 2 ô Thao tác nhanh; menu khay "Chụp & quay màn hình" |
| `Infrastructure/CaptureSelfTest.cs` | `--test-capture <thư mục>`: PoC chụp + quay một cửa sổ thử **ngoài màn hình** (không chụp màn hình người dùng) + thử bộ mã hóa |

**PoC/đo (bản Release một tệp, sandbox):** Windows.Graphics.Capture có trên build 26300. Chụp cửa sổ thử: 157 ms. Quay cửa sổ đứng yên giới hạn 3 s: dừng đúng giới hạn, 13 mẫu, MP4 Windows đọc được dài 3,07 s (trước khi sửa: 1 khung, video 0,03 s). Bộ mã hóa: 90 khung 1280×720 @30 fps trong 0,40 s, CPU app 469 ms (gồm cả tạo khung), MP4 3,00 s. 379/379 test (thêm 22: chọn màn hình/cắt vùng/màn hình tọa độ âm, tên tệp không trùng, giới hạn thời lượng, sửa cấu hình sai, phím tắt mới, lưu-đọc cài đặt, lệnh `--test-capture`, điều hướng trang).

**Giới hạn:** chưa chụp/quay **nội dung màn hình thật** bằng thao tác thật (máy đang chơi game; không được chụp màn hình của người dùng) — cửa sổ ngoài màn hình không được Windows vẽ nên chỉ có khung tĩnh. Chưa quay một vùng hay một cửa sổ, chưa có âm thanh.

## Phase 6 — Sẵn sàng phát hành (2026-10-18)

| Tệp | Vai trò |
|---|---|
| `Core/Install/InstallLayout.cs` | Cài theo người dùng: `%LOCALAPPDATA%\Programs\Qesktop Easy`, lối tắt menu Start, mục `HKCU\…\Uninstall\QesktopEasy`; chỉ cho xóa đúng thư mục chương trình (tên "Qesktop Easy" trong "Programs", có exe) |
| `Infrastructure/Setup.cs`, `Views/UninstallWindow.*` | `--install [--quiet] [--no-launch]`, `--uninstall [--quiet]`: đóng bản đang chạy, chép đúng các tệp trong `app-files.txt`; gỡ: đưa mục trong box về Desktop (trùng tên → "(2)"), luôn hiện lại biểu tượng đã ẩn, xóa thư mục box rỗng, gỡ tác vụ/Run/menu/lối tắt/mục Ứng dụng, xóa thư mục chương trình sau khi thoát **chỉ khi** trong đó không có tệp lạ, giữ dữ liệu trừ khi người dùng chọn xóa |
| `SimpleFences.App.csproj` | Target `WriteInstallManifest` ghi `app-files.txt` khi publish |
| Cài đặt → Khởi động | Thẻ "Cài đặt vào máy" (bản di động) / đường dẫn đã cài |
| `README.md`, `docs/images` | README tiếng Việt cho Qesktop Easy (yêu cầu hệ thống trung thực, quyền riêng tư, ghi nguồn MET, giới hạn, việc cần làm trước khi phát hành); ảnh render mới |
| Chuỗi | Sửa câu "không gửi dữ liệu đi đâu" (sai từ khi có widget thời tiết) thành "Không telemetry. Chỉ widget thời tiết dùng mạng (MET Norway)" — đã kiểm tra trong mã: chỉ `WeatherService` dùng mạng |

**Kiểm thử cài đặt/gỡ (bản Release, sandbox):** cài `--quiet --no-launch` → mã 0, chép 3 tệp (`QesktopEasy.exe`, `Assets\app.ico`, `app-files.txt`), có lối tắt và mục Ứng dụng (tên, phiên bản 0.9.0, kích thước 216.969 KB, lệnh gỡ trỏ vào exe đã cài). Gỡ `--uninstall --quiet` **từ bản đã cài** → mã 0: 2 tệp trong box về Desktop, tệp trùng tên thành `ghi chú (2).txt` (tệp có sẵn giữ nguyên nội dung), thư mục `Desktop\Qesktop Easy` biến mất, lối tắt/khóa registry/thư mục chương trình đã xóa, dữ liệu còn. Không chạy cài/gỡ trên đường dẫn thật (quy tắc mọi lần chạy thử đều trong sandbox); phần đường dẫn thật được kiểm bằng unit test. 389/389 test (thêm 10: bố cục cài đặt, mục Ứng dụng, chặn xóa thư mục không phải của app, lọc tệp chép, nhận diện bản đã cài, lệnh dòng lệnh, khôi phục Desktop khi gỡ với tệp trùng tên/biểu tượng ẩn/tệp lạ trong thư mục box).

**Đo trên cấu hình thấp (giới hạn 2 luồng CPU, bản Release một tệp, sandbox, 4 box × 10 mục):**

| Mức | Khởi động (từ lúc tạo tiến trình) | RAM riêng | CPU nhàn rỗi 20 s | GDI |
|---|---|---|---|---|
| Low | 804 ms | 47,7 MB | 16 ms | 77 |
| Medium | 740 ms | 52,1 MB | 0 ms | 97 |
| High | 866 ms | 53,6 MB | 0 ms | 99 |

Không nén bản một tệp: bản nén nhỏ hơn (87 MB so với 222 MB) nhưng RAM riêng 171 MB thay vì 53 MB và khởi động chậm hơn ~0,3 s.

**Kiểm tra khác:** cấu hình cũ thiếu các trường mới (widget, tự động hóa, chụp màn hình) đọc được với giá trị mặc định, 0 cảnh báo; giá trị sai được sửa (có test). Quyền riêng tư: chỉ `WeatherService` mở kết nối mạng, chỉ sau khi chọn địa điểm. **Chưa kiểm thử thật:** khởi động lại Explorer (sẽ tắt thanh tác vụ khi người dùng đang chơi game), nhiều màn hình/DPI khác nhau (máy có một màn hình 2560×1440), Windows 10.

**Bản phát hành** (`artifacts/`): `QesktopEasy-0.9.0-win-x64.zip` (78,4 MB, exe tự chứa 222 MB), `QesktopEasy-0.9.0-win-x64-framework-dependent.zip` (6,9 MB, cần .NET 10 Desktop Runtime), `SHA256SUMS.txt`.

## Bảng trạng thái tính năng

| Tính năng | Trạng thái | Ghi chú |
|---|---|---|
| Box, kéo thả, menu Shell, sắp xếp tùy ý, ẩn biểu tượng, Desktop dùng chung | Tested | Kế thừa từ bản cá nhân (có bằng chứng dùng thật) |
| Graphics Presets Low/Medium/High | Tested | Đo lại ở Phase 6; hoạt ảnh hover/mở box chưa xem bằng chuột thật |
| Giảm hoạt ảnh / trong suốt / hiệu ứng khi dùng pin | Tested (logic) | Chuyển pin ↔ sạc chưa thử trên laptop thật |
| Onboarding 5 bước có Bỏ qua | Implemented | Logic có test, giao diện đã render; chưa đi qua bằng chuột thật |
| Cài đặt Cơ bản / Nâng cao (gồm Chụp & quay, Thử nghiệm) | Tested | Render mọi trang, test điều hướng |
| Thao tác nhanh | Implemented | Render + sandbox; chưa bấm khay/nhấn phím thật |
| Phím tắt riêng từng thao tác + kiểm tra xung đột | Tested (logic) | Sandbox không đăng ký phím toàn cục |
| Sao lưu `.qebackup` (cấu hình, bố cục, ghi chú, nhắc hẹn) / đặt lại | Tested | Hộp thoại chọn tệp chưa thử bằng tay |
| Widget đồng hồ | Tested | Sandbox + render |
| Widget ghi chú (tự lưu, khôi phục khi khởi động lại) | Tested | Test lưu/đọc/tệp hỏng; gõ thật chưa thử |
| Widget nhắc hẹn (lặp, bị lỡ, thông báo) | Tested | Test lịch + chạy sandbox (đúng giờ, báo lỡ một lần) |
| Widget thời tiết (MET Norway) | Tested | Gọi thật, đệm, `Expires`; liên hệ = trang GitHub của dự án |
| Gợi ý box (một lần mỗi mục) | Partially Supported | Logic + phát hiện tệp đã chạy; lời gợi ý trên màn hình chưa thấy vì máy luôn "bận" (đang chơi game) |
| Dọn Desktop (không xóa, xem trước, hoàn tác) | Implemented | Logic có test, hộp thoại đã render; chưa chạy trên Desktop thật |
| Tìm nhanh (Quick Launcher) | Implemented | Xếp hạng có test, cửa sổ đã render |
| Profile | Implemented | Ghi/áp dụng có test |
| Chế độ tập trung / laptop | Tested (logic) | Chế độ laptop đã chạy sandbox |
| Chụp màn hình (vùng/màn hình/cửa sổ, PNG/JPEG, clipboard) | Partially Supported | Pipeline chụp + lưu PNG đã chạy thật (cửa sổ thử); chụp nội dung màn hình thật và chọn vùng bằng chuột chưa thử |
| Quay màn hình (MP4, 30 s–3 phút, tự dừng, chỉ báo) | Partially Supported | Thử nghiệm: mã hóa + tự dừng + lưu MP4 đã kiểm chứng; quay nội dung màn hình thật chưa thử; chưa quay vùng/cửa sổ |
| Âm thanh khi quay | Not Implemented | Mặc định đặc tả là tắt |
| Cài đặt / gỡ cài đặt theo người dùng | Tested | Sandbox end-to-end + unit test; đường dẫn thật chưa chạy |
| Khôi phục Desktop khi gỡ | Tested | Test + sandbox (trùng tên, biểu tượng ẩn, tệp lạ) |
| Kiểm tra cập nhật 2 tuần/lần qua GitHub Releases, cập nhật một chạm có kiểm tra SHA-256 | Implemented | 26 test (lịch, phiên bản, JSON, chỉ tải từ repo, SHA-256); máy chủ: `giaquocb25/QesktopEasy`, bản phát hành do GitHub Actions build khi đẩy tag `v*` |
| Windows 10, nhiều màn hình DPI khác nhau, phục hồi khi Explorer khởi động lại | Implemented | Có đường xử lý và test mô phỏng; chưa kiểm thử trên máy thật (xem Phase 6) |
