# Báo cáo kiểm thử — Ngăn Nắp 0.2.0 (trước đây SimpleFences 0.1.0)

## Bổ sung ở 0.2.1 — khởi động nhanh hơn sau khi đăng nhập

Đo trên máy thật (Event Log `Microsoft-Windows-Shell-Core/Operational`, lần đăng nhập 2026-10-18 08:16):

| Mốc | Thời điểm |
|---|---|
| Máy khởi động xong (LastBootUpTime) | 08:16:25 |
| Explorer khởi động | 08:16:41.2 |
| Explorer bắt đầu xử lý mục Run | 08:16:45.5 (chờ ~4 s) |
| iCUE, rồi Google Drive (chạy lần lượt, Explorer chờ từng cái) | 08:16:46.1 → 08:16:52.7 |
| Explorer gọi chạy Ngăn Nắp | 08:16:52.7 (**11,5 s sau Explorer**) |
| Tiến trình Ngăn Nắp được tạo | ~08:16:57.4 (tạo tiến trình chậm lúc máy vừa khởi động) |
| Ngăn Nắp hiện box (`Startup finished`) | 08:16:59.3 |

Thử nghiệm: bản sao mới (Defender chưa quét) của bản tự chứa 142 MB mất 1,4 s để tạo tiến trình, bản framework-dependent 0,7 s nhưng tổng thời gian 3,2 s vì nhiều DLL bị quét; lần chạy sau đó cả hai chỉ 7 ms. Kết luận: phần chậm chính là hàng đợi mục Run, nên khởi động được chuyển sang tác vụ Task Scheduler chạy khi đăng nhập.

| Kiểm thử | Kết quả |
|---|---|
| Unit + integration test | **187/187 PASS** (thêm `StartupTaskTests`: XML tác vụ đúng — đăng nhập của đúng user, không nâng quyền, không giới hạn thời gian, ưu tiên bình thường, không chặn khi dùng pin; đăng ký → kiểm tra → xóa một tác vụ thật **không cần quyền Administrator**, không để sót tác vụ) |
| Runtime sandbox | **19/20 PASS** (mục còn lại: phím tắt Ctrl+Alt+D đang được bản thật giữ, đúng thiết kế) |
| Chưa kiểm thử | Đăng nhập thật bằng tác vụ (cần khởi động lại máy); đường "khởi động trước Explorer" (chờ cửa sổ Desktop, thêm lại icon khay) chưa chạy được vì không thể tắt Explorer trên máy đang dùng |

## Bổ sung ở 0.2.0

| Bộ kiểm thử | Kết quả |
|---|---|
| Unit + integration test (xUnit) | **185/185 PASS** (thêm 33: sắp xếp tùy ý, chuyển dữ liệu khi đổi tên, đa ngôn ngữ, dừng bản cũ) |
| Runtime sandbox, bản Debug `NganNap.exe` | **19/20 PASS**. Mục không đạt: cảnh báo "Hotkey Ctrl+Alt+D could not be registered (error 1409)" vì bản thật đang chạy trên máy giữ phím tắt đó; đúng như thiết kế |
| Render giao diện tiếng Việt và tiếng Anh (`--render-ui <dir> vi\|en`) | 28 ảnh mỗi ngôn ngữ, không lỗi; nút gạt hiện "Bật/Tắt" ↔ "On/Off"; vạch chèn khi kéo icon hiển thị đúng chỗ |
| Build Debug + Release toàn solution | 0 warning, 0 error |

- **Sắp xếp tùy ý** (`ManualOrderTests`, 24 trường hợp): chèn vào mọi khe (đầu, giữa, cuối, kéo nhiều mục, mục mới từ ngoài vào, không phân biệt hoa thường), kẹp chỉ số khe; tìm khe theo tọa độ trong lưới nhiều hàng (nửa trái/phải ô, sau hết hàng, dưới mọi hàng → cuối, trên hàng đầu); vạch chèn cao bằng hàng; bộ sắp xếp theo thứ tự đã lưu, mục mới xếp cuối theo tên, thư mục không bị đẩy lên đầu; `ConfigValidator` dọn tên trùng/đường dẫn/rỗng và không cho "Tùy ý" làm kiểu mặc định.
- **Đổi tên → chuyển dữ liệu** (`RenameMigrationTests`, 5): thư mục dữ liệu cũ được đổi tên một lần, đầy đủ nội dung; thư mục mới đã có thì thắng và thư mục cũ được để nguyên; **thư mục cũ có tệp đang mở → tiếp tục dùng thư mục cũ, không sao chép, không mất gì**; cài mới dùng tên mới; readme cũ trong thư mục box được thay chứ không bị nhân đôi.
- **Dừng bản cũ** (`LegacyInstanceTests`): một "bản cũ" giả (id ngẫu nhiên, không phải app thật) nhận đúng lệnh `exit` qua pipe, `StopOther` chờ tới khi nó thoát.
- **Đa ngôn ngữ**: mọi ngôn ngữ có đủ khóa của `Strings.resx`, cùng tham số `{n}`, không rỗng, định dạng hợp lệ; satellite assembly `en` nạp được; danh sách ngôn ngữ khớp `GlobalSettings.SupportedLanguages`.
- **Chưa kiểm thử bằng thao tác thật:** kéo icon bằng chuột trong box (không giả lập chuột trên máy đang dùng), đổi ngôn ngữ trong cửa sổ Cài đặt đang mở (đường mở lại cửa sổ).

## Phiên bản 0.1.0

- Ngày: 2026-10-17
- Máy: Windows 11 Pro build 26300 x64, 16 luồng CPU, 1 màn hình 2560×1440 @ 100%
- .NET SDK 10.0.402, runtime 10.0.13
- Không có máy/VM Windows 10 để kiểm thử.

Trong suốt phiên kiểm thử, người dùng đang sử dụng máy (chơi game) và yêu cầu không làm gián đoạn màn hình. Vì vậy, sau PoC, mọi kiểm thử runtime được chạy trong **sandbox** (`SIMPLEFENCES_SANDBOX`: dữ liệu và "Desktop" nằm trong thư mục tạm, không ghi registry), không giả lập chuột/bàn phím, không bật Show desktop. Giao diện được kiểm tra bằng render ngoài màn hình (`--render-ui`) và `PrintWindow`, không kích hoạt cửa sổ.

## Tổng hợp

| Bộ kiểm thử | Kết quả |
|---|---|
| Unit + integration test (xUnit) | **152/152 PASS** (gồm 23 test cho chế độ ẩn biểu tượng và ẩn hoàn toàn, thêm sau bản đầu) |
| PoC tích hợp Desktop (`poc/SimpleFences.Poc --interactive`) | **27/27 PASS** (sau khi sửa lỗi Win+D, xem [poc-results.md](poc-results.md)) |
| Runtime sandbox, bản Release | **20/20 PASS** |
| Mô phỏng Explorer khởi động lại / đổi màn hình / thức dậy | **PASS** cả 3, không WARN/ERROR |
| Theo dõi focus (lấy mẫu 100 ms) | **0/164** và **0/117** mẫu SimpleFences là foreground |
| Build Debug + Release toàn solution | 0 warning, 0 error |

## Unit và integration test (129)

| Nhóm | Nội dung chính |
|---|---|
| `FileTransferService` | Di chuyển tệp/thư mục từ Desktop, giữa box; tạo lối tắt cho mục ở nơi khác; sao chép `.lnk` ngoài Desktop; tùy chọn "chỉ lối tắt"; trùng tên → `a (2).txt`; **đích xuất hiện giữa lúc lập kế hoạch và thực hiện → không ghi đè**; tệp bị khóa → báo lỗi `Locked`, các mục khác vẫn chạy; nguồn biến mất → `NotFound`; đưa mọi mục về Desktop (kể cả tệp ẩn) với tên duy nhất; không xóa thư mục box còn nội dung |
| `BoxStorage` | Thư mục gốc ẩn + marker + readme; **không chiếm thư mục "SimpleFences" có sẵn của người dùng**; phát hiện thư mục box mồ côi |
| `NameCollision`, `LayoutMath`, `NaturalStringComparer`, `ItemSorter`, `BoxStyle`, `ConfigValidator`, `LayoutReconciler` | Đặt tên kiểu Explorer; kẹp box vào màn hình (màn hình bị tháo, box quá lớn, tiêu đề ngoài màn hình); đổi kích thước giữ cạnh đối diện; bắt dính cạnh/lưới; xếp tầng; sắp xếp tự nhiên có tiếng Việt; sửa cấu hình hỏng (ID trùng, thư mục `..\..\Windows`, kích thước sai, phím tắt sai) |
| `ConfigStore`, `AtomicFile`, `ConfigMigrator` | Lưu/đọc khứ hồi; `.bak` là bản trước; **primary hỏng → đọc `.bak`, cách ly tệp hỏng, lần lưu sau không ghi đè `.bak` tốt**; mọi bản hỏng → `lastgood`; tất cả hỏng → mặc định; tệp `.tmp` dở dang bị bỏ qua; **cấu hình từ phiên bản mới hơn → chỉ đọc, không bị ghi đè**; chú thích/dấu phẩy thừa; migration theo bước |
| `SnapshotStore`, `ConfigExchange`, `MoveJournal` | Khứ hồi snapshot, tên tiếng Việt → slug; dọn snapshot tự động nhưng giữ snapshot thủ công; snapshot hỏng bị bỏ qua chứ không xóa; từ chối xóa ngoài thư mục snapshot; import từ chối tệp rác/tệp phiên bản mới; nhật ký JSON Lines |
| Shell (Windows thật) | Tạo/đọc `.lnk` bằng `IShellLink`; lấy icon thật + tên hiển thị; icon chung cho tệp không tồn tại; mũi tên lối tắt; liệt kê menu chuột phải thật; tìm cửa sổ Desktop; thông tin màn hình; tên loại tệp |
| App | Dòng lệnh + khứ hồi lệnh qua pipe; `BoxViewModel.SyncItems` giữ ô cũ (icon, lựa chọn) và theo thứ tự mới, nạp lại icon khi tệp đổi; box thu gọn luôn hiện tiêu đề; nền 0% vẫn nhận chuột (alpha ≥ 1/255); ánh xạ độ trong suốt, từ chối mã màu sai; **mọi khóa chuỗi trong mã/XAML đều có trong `Strings.resx`**, mọi chuỗi định dạng hợp lệ |

### Chế độ "Ẩn biểu tượng trên Desktop" (12 test)

Tệp giữ nguyên đường dẫn và nội dung, chỉ được đặt thuộc tính Hidden; box nhận lối tắt mới (hoặc bản sao nếu mục gốc là `.lnk`); thư mục cũng ẩn được; mục ngoài Desktop không bao giờ bị ẩn; mục người dùng đã ẩn sẵn được ghi nhận và **không bao giờ bị hiện lại**; "Đưa về Desktop" hiện lại mục gốc, xóa lối tắt trong box và không tạo bản trùng; mục gốc đã bị xóa thì lối tắt được **di chuyển** ra Desktop chứ không bị xóa; tệp nằm ngoài thư mục box không bao giờ bị xóa dù khớp sổ ghi; sổ ghi hỏng/trùng được dọn; sổ ghi được lưu và đọc lại.

### "Ẩn hoàn toàn" và Desktop dùng chung (11 test, `HideCompletelyTests`)

Ẩn hoàn toàn đặt Hidden + System, đưa về Desktop gỡ cả hai; **thuộc tính System có sẵn không bao giờ bị gỡ**; bật/tắt tùy chọn nâng cấp/hạ cấp các mục đang ẩn (chạy lại không đổi gì); nhiều mục dùng chung được ẩn bằng **đúng một** lần nâng quyền, mục của người dùng không đi qua nâng quyền; **từ chối UAC → box giữ bản sao, bản gốc vẫn hiện, không ghi sổ**; tắt "ẩn cả Desktop dùng chung" → chỉ sao chép, không nâng quyền; hiện lại mục dùng chung mà bị từ chối → lỗi `AccessDenied`, lối tắt trong box được giữ, thử lại thì thành công; đối chiếu tự động không bao giờ tự hiện lại mục dùng chung; "Hiện lại mọi biểu tượng" chạy được cả khi lối tắt trong box đã mất; **trình trợ giúp nâng quyền chỉ đụng tới mục nằm trực tiếp trong thư mục cho phép** (từ chối thư mục con, thư mục khác và đường dẫn `..`); định dạng tệp yêu cầu khứ hồi đúng, bỏ qua dòng rác.

Kiểm thử thêm trên exe thật, không nâng quyền: `SimpleFences.exe --set-attributes` với yêu cầu trỏ tới tệp trong thư mục tạm và tới `C:\Users\Public\Desktop\..\Documents\desktop.ini` → thoát mã 0, tệp kết quả rỗng, thuộc tính tệp không đổi.

## Runtime sandbox (bản Release, framework-dependent)

`runtime-test.ps1`: khởi động với cấu hình 2 box (1 thu gọn), kiểm tra bằng Win32 từ một tiến trình khác.

| Kiểm tra | Kết quả |
|---|---|
| Khởi động, không chiếm focus | PASS |
| Thời gian khởi động | 617 ms trong controller, **902 ms** từ lúc tạo tiến trình |
| 2 cửa sổ box, `WS_EX_TOOLWINDOW \| WS_EX_NOACTIVATE` | PASS |
| Mọi box nằm ngay trên Desktop, dưới mọi cửa sổ ứng dụng (đi theo z-order thật) | 2/2 |
| Box thu gọn chỉ cao bằng tiêu đề | 34 px / 260 px |
| `FileSystemWatcher`: thêm, đổi tên, xóa tệp từ bên ngoài → box cập nhật sau debounce | PASS (3 → 4 → 3 mục) |
| `--toggle` từ lần chạy thứ hai: ẩn, rồi hiện lại vẫn đúng lớp Desktop | PASS; không tạo tiến trình thứ hai; không chiếm focus |
| Cấu hình được lưu | PASS |
| `--exit` → thoát mã 0, không còn tiến trình, log "exited cleanly", `config.json` hợp lệ | PASS |
| Không có WARN/ERROR trong log | PASS |

## Hiệu năng (đã đo, không ước lượng)

| Bản build | Khởi động (tạo tiến trình → sẵn sàng) | CPU nhàn rỗi | Private bytes | Working set |
|---|---|---|---|---|
| Release, framework-dependent | 0,90 s | **0 ms / 60 s** | 72,6 MB | 138 MB |
| Release, tự chứa một tệp, **có nén** | 1,09 s | — | 141,4 MB | 204 MB |
| Release, tự chứa một tệp, **không nén + ReadyToRun** (bản phát hành) | **0,58 s** | — | **68,2 MB** | 130 MB |

Phân bố CPU theo thời gian (bản Release, mẫu 10 s): 2000 ms (0–10 s, khởi động + JIT) → 438 ms → 0 → 47 → **0 ms ở mọi khoảng còn lại tới 150 s**. Trong 150 s: 4 sự kiện foreground, 44 tick của timer neo z-order (tự dừng), 1 lần phải neo lại.

Working set lớn hơn private bytes chủ yếu do các thư viện WPF/DirectX và các icon handler của Shell được nạp vào tiến trình; đây là bộ nhớ dùng chung, không phải bộ nhớ riêng của SimpleFences.

## Mô phỏng sự kiện hệ thống

`events-sim.ps1` gửi thông điệp **chỉ tới các cửa sổ của tiến trình SimpleFences trong sandbox**:

| Sự kiện | Mô phỏng bằng | Kết quả |
|---|---|---|
| Explorer khởi động lại | `TaskbarCreated` | Icon khay được xóa và thêm lại, box được neo lại; không WARN |
| Đổi độ phân giải / màn hình | `WM_DISPLAYCHANGE` | Box được kẹp lại vào vùng làm việc |
| Thức dậy sau sleep | `WM_POWERBROADCAST` (`PBT_APMRESUMESUSPEND`) | Box được neo lại và làm mới nội dung (2 box) |

Đây là mô phỏng đường xử lý trong ứng dụng, **không** thay cho khởi động lại Explorer thật hay sleep/wake thật.

## Lỗi phát hiện trong quá trình kiểm thử và cách xử lý

| # | Lỗi | Phát hiện bởi | Xử lý |
|---|---|---|---|
| 1 | Sau Win+D, box bị Desktop che; khi tắt Show desktop, box bị kẹt **trên** một số cửa sổ ứng dụng (Explorer đổi z-order *sau* sự kiện foreground) | PoC | `DesktopLayerKeeper`: kiểm tra lại 12 × 100 ms sau mỗi sự kiện, tự dừng |
| 2 | Tệp thử của PoC bị thả xuống Desktop thật khi box đang bị che | PoC | Tệp được xác minh và xóa; PoC chỉ nhả chuột khi box nằm dưới con trỏ, nếu không thì nhấn Esc |
| 3 | Khởi động không tham số **mở và kích hoạt cửa sổ Cài đặt**, làm mất focus của ứng dụng người dùng đang dùng (xảy ra 2 lần trong lúc kiểm thử) | Runtime test (FAIL "không lấy focus") | Lần chạy đầu không tham số chạy lặng lẽ; Cài đặt chỉ mở khi được yêu cầu |
| 4 | Box mới có thể nháy lên trên ứng dụng khác trong một khung hình (z-order được đặt sau khi hiện) | Rà soát mã sau PoC | Neo z-order khi cửa sổ còn ẩn |
| 5 | "Tạo box tại đây" từ menu Desktop: tiến trình chính không có quyền đưa ô đổi tên lên foreground | Rà soát mã | Lần chạy thứ hai gọi `AllowSetForegroundWindow` trước khi chuyển lệnh |
| 6 | Bản tự chứa có nén dùng 141 MB private | Đo hiệu năng | Phát hành bản không nén (68 MB) |
| 7 | Bản tự chứa thiếu `app.ico` → icon khay trống | Kiểm tra thư mục publish | `ExcludeFromSingleFile` + dự phòng lấy icon nhúng trong exe |
| 8 | Trang Settings lỗi `StaticResource` khi nạp | Render UI | Đưa style lên cấp Application, màu sáng/tối vẫn theo từng cửa sổ |
| 9 | Ô mã màu mất style Fluent; tiêu đề "căn giữa" bị lệch; hộp thoại xem trước cắt mất tên đích | Render UI | Sửa style, bố cục tiêu đề, nội dung dòng chi tiết |
| 10 | `BG1002 ... .baml cannot be found` khi build tăng dần | Build | Lỗi của trình biên dịch markup WPF; build `--no-incremental` (ghi trong README) |
| 11 | Script kiểm thử đọc sai tiếng Việt (PowerShell 5.1, không BOM) | Runtime test | Lưu script UTF-8 có BOM |

## Chưa kiểm thử (cần kiểm thử thủ công)

Các chức năng dưới đây **đã được cài đặt**, logic bên dưới có unit test, cơ chế Windows liên quan đã được PoC kiểm chứng, nhưng **chưa được chạy end-to-end bằng thao tác chuột thật trong ứng dụng hoàn chỉnh**, vì người dùng đang dùng máy và yêu cầu không gián đoạn màn hình:

| # | Kịch bản | Cách kiểm thử thủ công |
|---|---|---|
| M1 | Kéo biểu tượng từ Desktop vào box | Kéo một tệp thử; tệp biến khỏi Desktop, xuất hiện trong box và trong `Desktop\SimpleFences\Box_*`; `moves.log` có dòng `Move` |
| M2 | Kéo từ box ra Desktop / Explorer / box khác | Tệp di chuyển tương ứng; box tự cập nhật |
| M3 | Nhấp đúp mở; menu chuột phải (Mở bằng, Thuộc tính, Đổi tên, Xóa, Đưa về Desktop) | Mỗi lệnh chạy đúng; "Đổi tên" mở ô sửa tại chỗ |
| M4 | Di chuyển, đổi kích thước, bắt dính, giữ Alt | Vị trí được lưu sau khi khởi động lại |
| M5 | Thu gọn / mở khi di chuột / nhấp đúp tiêu đề | Đúng theo cài đặt |
| M6 | Đổi tên box; menu box (sắp xếp, kích thước icon, thêm tệp/thư mục, mở thư mục, xóa box) | Xóa box hiện danh sách và đưa tệp về Desktop |
| M7 | Trình chỉnh giao diện từng box: xem trước, Hủy hoàn tác, Áp dụng cho mọi box | |
| M8 | Vẽ box quanh biểu tượng có sẵn | Danh sách nhận diện đúng các biểu tượng trong vùng |
| M9 | Cài đặt: mọi trang, phím tắt mới, khôi phục mặc định + Hoàn tác, snapshot, xuất/nhập, Đưa tất cả về Desktop | |
| M10 | Khay hệ thống: nhấp, menu, ẩn/hiện, phím tắt Ctrl+Alt+D | |
| M11 | Lần chạy đầu: cửa sổ chào mừng, mục registry khởi động cùng Windows và menu Desktop | |
| M12 | Khởi động lại Explorer thật (`taskkill /f /im explorer.exe` rồi chạy `explorer.exe`) | Box còn nguyên, icon khay quay lại |
| M13 | Sleep → wake; đổi độ phân giải; cắm/tháo màn hình phụ; tỉ lệ hiển thị 125–200% | Box nằm trong vùng nhìn thấy; vị trí gốc được giữ khi màn hình quay lại |
| M14 | Windows 10; máy có phần mềm hình nền động (bố cục WorkerW) | Box hiện trên hình nền, dưới ứng dụng |
| M15 | Chạy "Run as administrator" | Có thông báo cảnh báo kéo thả bị chặn |
| M16 | Desktop đặt trong OneDrive, tệp "chỉ có trên đám mây" | Di chuyển không tải tệp xuống; không hiện ảnh thu nhỏ |
| M17 | Bật "Ẩn biểu tượng trên Desktop", kéo một tệp và một lối tắt vào box | Biểu tượng biến khỏi Desktop ngay; tệp vẫn ở đường dẫn cũ (có thuộc tính Hidden); box hiện tệp (không có mũi tên) và lối tắt; "Đưa về Desktop" làm biểu tượng hiện lại; xóa lối tắt trong box bằng Explorer cũng làm biểu tượng hiện lại |
| M18 | Explorer bật *Hiện mục ẩn*; "Ẩn hoàn toàn" bật; kéo lối tắt vào box | Biểu tượng biến mất hẳn (không hiện mờ); "Đưa về Desktop" làm nó hiện lại bình thường |
| M20 | Kéo một icon tới giữa hai icon khác trong cùng box; kéo một icon từ box khác vào giữa box đang ở kiểu Tùy ý | Vạch dọc hiện đúng khe; icon nằm đúng chỗ thả; menu Sắp xếp theo hiện "Tùy ý" được chọn; khởi động lại vẫn giữ thứ tự |
| M21 | Cài đặt → Giao diện → Ngôn ngữ → English rồi Tiếng Việt | Cửa sổ Cài đặt mở lại đúng chỗ, đúng trang; tooltip box, menu khay, menu chuột phải Desktop đổi theo |
| M19 | Bật "Ẩn cả biểu tượng trên Desktop dùng chung" khi box đã có bản sao Chrome/Edge | Hộp thoại đề nghị ẩn bản gốc → một lần UAC → biểu tượng dùng chung biến mất; từ chối UAC thì không có gì thay đổi; "Hiện lại mọi biểu tượng đã ẩn" → một lần UAC → hiện lại |
