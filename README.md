# Qesktop Easy

Sắp xếp Desktop Windows gọn gàng bằng các **box**, thêm **widget** (đồng hồ, thời tiết, ghi chú, nhắc hẹn), **chụp và quay màn hình**, **dọn Desktop** an toàn, **tìm nhanh**, **profile** và **chế độ tập trung**. Mọi thứ chạy trên máy của bạn: không tài khoản, không telemetry.

Phiên bản **0.9.0** · **GQ** · *Product by Opus 5.5*. Tên mã trong mã nguồn vẫn là `SimpleFences.*`.

![Box](docs/images/box-dark.png)

## Tính năng

| Nhóm | Có gì |
|---|---|
| **Box trên Desktop** | Tạo không giới hạn, kéo để di chuyển và đổi kích thước (bắt dính lưới/cạnh màn hình/box khác), đổi tên, thu gọn (tự mở khi di chuột), sắp xếp theo tên/loại/ngày hoặc kéo tự sắp xếp, biểu tượng và menu chuột phải thật của Windows, kéo thả vào/ra/giữa các box. Xóa box **không bao giờ xóa tệp**. |
| **Giao diện** | 3 mức đồ họa **Thấp / Trung bình / Cao** (khác nhau thật: cửa sổ đặc, trong suốt, kính mờ theo hình nền), chủ đề Tối/Sáng/Theo Windows, màu, bo góc, cỡ biểu tượng, xem trước trực tiếp. Tự giảm hiệu ứng khi chạy pin hoặc khi Windows tắt hiệu ứng. |
| **Widget** | Đồng hồ (giây/ngày tùy chọn), thời tiết (dữ liệu MET Norway), ghi chú nhiều màu (tự lưu), nhắc hẹn có lặp lại và thông báo Windows; nhắc hẹn bị lỡ khi máy tắt được báo khi mở lại. |
| **Chụp & quay màn hình** | Chụp một vùng (kéo chuột), cả màn hình, màn hình bất kỳ hoặc cửa sổ đang dùng; lưu PNG/JPEG, chép vào clipboard, đặt tên theo thời gian. Quay màn hình **(thử nghiệm)** ra MP4 tối đa 3 phút, không âm thanh, luôn có thanh đỏ với nút Dừng. |
| **Tự động hóa** | Gợi ý đưa mục mới trên Desktop vào box phù hợp (hỏi một lần), **Dọn Desktop** theo nhóm có xem trước và hoàn tác, **Tìm nhanh** (Ctrl+Alt+Space) ứng dụng/tệp trong box, Desktop và menu Start. |
| **Profile, tập trung, laptop** | Profile Công việc / Học tập / Cá nhân / tự tạo nhớ vị trí và trạng thái từng box, widget. **Chế độ tập trung** 25/50/90 phút ẩn box và widget không cần thiết. **Chế độ laptop** bớt hiệu ứng và cập nhật nền khi chạy pin. |
| **Thao tác nhanh** | Bấm biểu tượng khay hệ thống (hoặc Ctrl+Alt+Q): box mới, vẽ box, ẩn/hiện, tìm nhanh, ghi chú, nhắc hẹn, tập trung, dọn Desktop, profile, chụp/quay màn hình, lưu bố cục, cài đặt. |
| **Sao lưu** | Tự lưu, snapshot bố cục (thủ công và hằng ngày), xuất/nhập tệp `.qebackup` (cấu hình, bố cục, ghi chú, nhắc hẹn), khôi phục mặc định có Hoàn tác. |
| **Cài đặt** | Trang cơ bản (Giao diện, Hộp và biểu tượng, Widget, Chụp & quay, Phím tắt, Khởi động, Sao lưu) và nâng cao (Hiệu năng, Tích hợp Desktop, Chẩn đoán, Lưu trữ dữ liệu, Thử nghiệm). Tiếng Việt và English. |

| Cài đặt | Thao tác nhanh | Đang quay |
|---|---|---|
| ![Cài đặt](docs/images/settings-appearance.png) | ![Thao tác nhanh](docs/images/quick-actions.png) | ![Thanh quay](docs/images/record-indicator.png) |

| Widget thời tiết | Ghi chú | Nhắc hẹn | Tìm nhanh |
|---|---|---|---|
| ![Thời tiết](docs/images/widget-weather.png) | ![Ghi chú](docs/images/widget-note.png) | ![Nhắc hẹn](docs/images/widget-reminders.png) | ![Tìm nhanh](docs/images/launcher.png) |

## Yêu cầu hệ thống

- **Windows 11 x64.** Đã kiểm thử trên Windows 11 build 26300.
- **Windows 10 x64 phiên bản 2004 (build 19041) trở lên:** mã nguồn hỗ trợ, nhưng **chưa được kiểm thử trên Windows 10**.
- Bản `win-x64`: không cần cài thêm gì. Bản `win-x64-framework-dependent` nhỏ hơn nhưng cần [.NET 10 Desktop Runtime x64](https://dotnet.microsoft.com/download/dotnet/10.0).
- Quay màn hình cần trình điều khiển đồ họa hỗ trợ Windows Graphics Capture và bộ mã hóa H.264 của Windows (bản Windows "N" cần cài *Media Feature Pack*).
- **Không cần quyền Administrator.** Đừng chạy bằng "Run as administrator": Windows sẽ chặn kéo thả từ Desktop vào box.

## Cài đặt

1. Giải nén `QesktopEasy-0.9.0-win-x64.zip` vào một thư mục bất kỳ.
2. Chạy `QesktopEasy.exe`. Lần đầu có phần **hướng dẫn 5 bước** (ngôn ngữ, mức đồ họa đề xuất cho máy, màu box, box mẫu, cách dùng); bước nào cũng có **Bỏ qua**.
3. Muốn cài hẳn vào máy: **Cài đặt → Khởi động → Cài đặt vào máy → Cài đặt…** (hoặc chạy `QesktopEasy.exe --install`). Qesktop Easy được chép vào `%LOCALAPPDATA%\Programs\Qesktop Easy`, có lối tắt trong menu Start và một mục trong **Cài đặt Windows → Ứng dụng** để gỡ. Chỉ cho tài khoản của bạn, không cần Administrator.

Không cài cũng dùng được (bản di động): mọi chức năng như nhau, chỉ thiếu lối tắt menu Start và mục gỡ cài đặt.

**Khởi động cùng Windows** (bật sẵn, tắt trong Cài đặt → Khởi động): dùng một tác vụ Task Scheduler tên `QesktopEasy` chạy khi bạn đăng nhập, quyền thường, nên Qesktop Easy không phải xếp hàng sau các ứng dụng khởi động khác. Nếu không tạo được tác vụ, Qesktop Easy dùng mục *Run* trong registry.

## Cập nhật

Qesktop Easy tự kiểm tra **2 tuần một lần** (vài phút sau khi khởi động, hoặc khi máy thức dậy nếu đã đến hạn) xem trang [GitHub Releases](../../releases) của dự án có phiên bản mới không. Bật/tắt và **Kiểm tra ngay** trong **Cài đặt → Khởi động**.

- Có bản mới: hiện thông báo Windows; bấm vào để xem có gì mới, rồi chọn **Cập nhật ngay**, **Bỏ qua bản này** hoặc **Để sau**. Menu khay cũng có mục "Cập nhật lên phiên bản …".
- **Không tải hay cài gì khi bạn chưa bấm.** Khi bấm Cập nhật ngay: tải gói từ trang phát hành của dự án trên GitHub, kiểm tra SHA-256 với `SHA256SUMS.txt` đi kèm (sai là bỏ, không cài), rồi bản mới tự cài đè lên bản cũ, đóng và mở lại Qesktop Easy. Box, ghi chú, nhắc hẹn, cài đặt được giữ nguyên.
- Bản di động (chưa cài vào máy): nút **Mở trang tải về** thay cho cập nhật tự động.
- Lần kiểm tra chỉ gửi số phiên bản đang dùng (trong User-Agent) tới `api.github.com`. Không có mạng thì thử lại hôm sau.

## Gỡ cài đặt

**Cài đặt Windows → Ứng dụng → Qesktop Easy → Gỡ cài đặt.** Trước khi gỡ, Qesktop Easy:

1. đóng bản đang chạy (đã lưu mọi thứ);
2. **đưa các mục trong box về lại Desktop** (có thể bỏ chọn để giữ chúng trong thư mục `Desktop\Qesktop Easy`); trùng tên thì đặt tên mới kiểu `Báo cáo (2).docx`, **không ghi đè, không xóa tệp nào**;
3. **hiện lại mọi biểu tượng nó đã ẩn**;
4. gỡ tác vụ khởi động, mục *Run*, mục menu chuột phải Desktop, lối tắt menu Start, mục trong Cài đặt Windows và thư mục chương trình.

Dữ liệu của Qesktop Easy (`%LOCALAPPDATA%\QesktopEasy`: cài đặt, ghi chú, nhắc hẹn, snapshot) **được giữ lại** trừ khi bạn tích "Xóa cả dữ liệu". Ảnh chụp và video quay màn hình không bao giờ bị đụng tới. Gỡ không hỏi gì: `QesktopEasy.exe --uninstall --quiet` (luôn giữ dữ liệu).

Thư mục chương trình chỉ bị xóa khi trong đó chỉ có các tệp do trình cài đặt chép vào (danh sách trong `app-files.txt`); nếu bạn để tệp riêng ở đó, thư mục được giữ lại.

## Sử dụng nhanh

| Việc cần làm | Cách làm |
|---|---|
| Mở Thao tác nhanh | Bấm biểu tượng Qesktop Easy ở khay hệ thống, hoặc **Ctrl+Alt+Q** |
| Menu đầy đủ | Nhấp chuột phải biểu tượng ở khay hệ thống |
| Tạo box | Thao tác nhanh → **Box mới**, hoặc chuột phải Desktop → *Hiện thêm tùy chọn* → **Tạo box Qesktop Easy tại đây** |
| Vẽ box quanh biểu tượng có sẵn | Thao tác nhanh → **Vẽ box**, kéo chuột, chọn mục |
| Ẩn/hiện mọi box và widget | **Ctrl+Alt+D** |
| Tìm và mở ứng dụng/tệp | **Ctrl+Alt+Space**, gõ vài chữ, Enter |
| Thêm widget | Khay hệ thống → **Thêm widget**, hoặc Cài đặt → Widget |
| Chụp một vùng | Thao tác nhanh → **Chụp màn hình** (Enter = cả màn hình, Esc = hủy) |
| Quay màn hình | Thao tác nhanh → **Quay màn hình**, chọn màn hình và thời lượng |
| Dọn Desktop | Thao tác nhanh → **Dọn Desktop**, xem trước, xác nhận; hoàn tác từ menu khay |
| Đổi profile | Thao tác nhanh → **Hồ sơ** |
| Chế độ tập trung | Thao tác nhanh → **Tập trung** (25/50/90 phút hoặc đến khi tắt) |

Phím tắt nào cũng đổi được trong **Cài đặt → Phím tắt**. Ứng dụng kiểm tra xung đột trước khi dùng: trùng phím tắt khác của Qesktop Easy, phím Windows dùng (Alt+F4…), phím các ứng dụng hay dùng (Ctrl+C…), hoặc phím đang bị ứng dụng khác giữ. Tập trung, chụp màn hình và quay màn hình **chưa có phím mặc định**.

## Widget

- **Đồng hồ:** giờ, ngày, giây (tắt giây khi ở chế độ laptop). Chỉ cập nhật đúng lúc đổi phút/giây, không chạy liên tục.
- **Thời tiết:** chọn địa điểm trong danh sách (khoảng 120 tỉnh thành Việt Nam và thành phố lớn, tìm không dấu được), °C hoặc °F. Chưa chọn địa điểm thì **không có yêu cầu mạng nào**. Cập nhật 30 phút/lần (90 phút khi ở chế độ laptop), có bộ nhớ đệm, tôn trọng thời hạn dữ liệu của máy chủ.
- **Ghi chú:** 6 màu, tối đa 20.000 ký tự, tự lưu sau khi ngừng gõ; xóa ghi chú có chữ thì được hỏi trước.
- **Nhắc hẹn:** một lần, hằng ngày, ngày làm việc, hằng tuần, hằng tháng; nhắc nhanh 15 phút / 1 giờ / tối nay / ngày mai. Thông báo bằng thông báo Windows. Nhắc hẹn đến hạn lúc máy tắt hoặc ngủ được báo **một lần** khi mở lại, kèm chữ "bị lỡ".

**Nguồn dữ liệu thời tiết:** [MET Norway](https://api.met.no/) (Viện Khí tượng Na Uy), API *Locationforecast 2.0*, giấy phép [CC BY 4.0 / NLOD](https://api.met.no/doc/License). Qesktop Easy chỉ gửi tọa độ làm tròn 2 chữ số thập phân (khoảng 1 km) của địa điểm bạn chọn.

## Chụp và quay màn hình

- Mở từ **Thao tác nhanh**, menu khay → **Chụp & quay màn hình**, hoặc phím tắt bạn tự đặt.
- **Ảnh chụp** lưu trong `Ảnh\Qesktop Easy` (đổi được), PNG hoặc JPEG, tên theo thời gian (`Ảnh chụp 2026-10-18 14.05.33.png`) hoặc đánh số. Bấm vào thông báo để mở thư mục. Không bao giờ ghi đè tệp có sẵn.
- **Quay màn hình (thử nghiệm):** hỏi màn hình cần quay, thời lượng tối đa (30 giây, 1, 2, 3 phút) và có hiện con trỏ không; đếm ngược 3 giây; trong lúc quay luôn có **thanh đỏ** ở đầu màn hình với thời gian và nút **Dừng** (thanh này không lọt vào video); tự dừng khi hết thời lượng. Video MP4 (H.264) lưu trong `Video\Qesktop Easy` (đổi được).
- **Không ghi micro, không ghi âm thanh hệ thống, không tự quay khi mở ứng dụng, không tải lên Internet.**
- Dùng Windows Graphics Capture và bộ mã hóa video có sẵn của Windows (card đồ họa nếu có); Qesktop Easy không kèm codec riêng. Cài đặt → Thử nghiệm có nút **Kiểm tra bộ mã hóa video** (mã hóa 2 giây hình mẫu, không chụp gì).

## Tệp của bạn được lưu ở đâu

Box hiển thị nội dung của một thư mục ẩn trên Desktop:

```
<Desktop của bạn>\Qesktop Easy\Box_xxxxxxxx\
```

- Mục kéo **từ Desktop** vào box mặc định được **di chuyển** vào thư mục này (cùng ổ, tức thời), nên đường dẫn tệp thay đổi. Muốn giữ nguyên đường dẫn: Cài đặt → Hộp và biểu tượng → **Ẩn biểu tượng trên Desktop thay vì di chuyển tệp** (tệp đứng yên, chỉ biểu tượng trên Desktop bị ẩn, box chứa lối tắt tới nó) hoặc chọn **Tạo lối tắt**.
- **Dọn Desktop** luôn dùng cách ẩn biểu tượng + lối tắt: không tệp nào bị di chuyển.
- Mục kéo từ nơi khác (thư mục khác, ổ khác) không bị di chuyển: box chỉ chứa lối tắt.
- **Không bao giờ ghi đè, không bao giờ xóa tệp.** Xóa box sẽ đưa nội dung về Desktop trước.
- Mọi lần di chuyển/tạo lối tắt/đổi tên được ghi vào `moves.log`.

| Tình huống | Cách khôi phục |
|---|---|
| Muốn mọi thứ trở lại Desktop | Khay hệ thống → **Đưa tất cả mục về Desktop…** |
| Biểu tượng bị ẩn mà không thấy trong box | Cài đặt → Tích hợp Desktop → **Hiện lại mọi biểu tượng đã ẩn** |
| Bố cục bị đổi ngoài ý muốn | Cài đặt → Sao lưu → **Snapshot** → Khôi phục (mỗi lần khôi phục/nhập/đặt lại đều tự lưu snapshot để hoàn tác) |
| Tệp cấu hình hỏng | Tự động đọc bản sao lưu; tệp hỏng được đổi tên chứ không bị xóa |
| Không mở được Qesktop Easy | Mở `Desktop\Qesktop Easy` trong Explorer (gõ đường dẫn vào thanh địa chỉ) và kéo tệp ra |

Dữ liệu ứng dụng: `%LOCALAPPDATA%\QesktopEasy\` gồm `config.json` (+ bản sao lưu), `notes.json`, `reminders.json`, `weather-cache.json`, `suggestions.json`, `snapshots\`, `logs\qesktopeasy.log` (tự xoay vòng), `moves.log`.

## Quyền riêng tư

- Không telemetry, không analytics, không tài khoản, không quảng cáo.
- Chỉ có hai kết nối mạng: **widget thời tiết** (sau khi bạn chọn địa điểm: dự báo từ `api.met.no` với tọa độ làm tròn) và **kiểm tra cập nhật** (2 tuần một lần tới `api.github.com`, tắt được). Không gửi tên, tệp, ảnh hay thông tin máy.
- Ảnh chụp, video, ghi chú, nhắc hẹn chỉ nằm trên máy của bạn.
- Thông tin chẩn đoán (Cài đặt → Chẩn đoán) chỉ được chép khi bạn bấm nút, và không chứa tên tệp, thư mục hay tên người dùng.

## Dòng lệnh

| Tham số | Tác dụng |
|---|---|
| *(không có)* | Chạy. Nếu đang chạy thì mở Cài đặt |
| `--settings` / `--quick-actions` | Mở Cài đặt / Thao tác nhanh |
| `--toggle` | Ẩn/hiện mọi box |
| `--new-box` / `--draw` | Tạo box tại con trỏ / vẽ box mới |
| `--exit` | Lưu và thoát bản đang chạy |
| `--install [--quiet] [--no-launch]` | Cài vào `%LOCALAPPDATA%\Programs\Qesktop Easy` (bản cập nhật dùng chính lệnh này để thay bản cũ) |
| `--uninstall [--quiet]` | Đưa Desktop về như cũ và gỡ cài đặt (`--quiet`: không hỏi, giữ dữ liệu) |
| `--unregister` | Chỉ gỡ tác vụ khởi động và các mục registry |
| `--test-capture <thư mục>` | Kiểm tra chụp/quay bằng một cửa sổ thử ngoài màn hình (không chụp màn hình của bạn) |
| `--render-ui <thư mục> [vi\|en]` | Dành cho phát triển: xuất ảnh giao diện ra PNG |

## Giới hạn đã biết

- **Chưa kiểm thử trên Windows 10**, nhiều màn hình với DPI khác nhau, khởi động lại Explorer thật, sleep/wake thật; các đường xử lý này được kiểm thử bằng mô phỏng.
- **Một số thao tác chưa được chạy bằng chuột/bàn phím thật** trong quá trình phát triển (bấm khay, phím tắt, đi qua hướng dẫn, chụp vùng, quay màn hình nội dung thật): đã kiểm chứng bằng test tự động, chạy sandbox và ảnh render. Xem [tiến độ và trạng thái tính năng](docs/progress.md).
- **Quay màn hình** là tính năng thử nghiệm: quay toàn bộ một màn hình (chưa quay một vùng hay một cửa sổ), không âm thanh, tối đa 3 phút; ứng dụng chạy toàn màn hình độc quyền (một số game cũ) có thể cho hình đen.
- **Box che biểu tượng Desktop nằm phía sau nó**; Qesktop Easy không can thiệp vào Explorer để dời biểu tượng.
- **Box không nhận bàn phím** (để không chiếm focus), trừ lúc đổi tên.
- **Vẽ box và chụp vùng** dùng một lớp phủ toàn màn hình, không dùng hook chuột toàn cục.
- **Menu chuột phải Desktop** trên Windows 11 nằm trong "Hiện thêm tùy chọn".
- Ẩn biểu tượng trên **Desktop dùng chung** (`C:\Users\Public\Desktop`) cần UAC mỗi lần.
- Gợi ý box chỉ xét mục mới xuất hiện trực tiếp trên Desktop (không quét ổ đĩa) và không hiện khi bạn đang chơi game toàn màn hình, trình chiếu hoặc ở chế độ tập trung.

## Dành cho nhà phát hành

Trước khi phát hành công khai:

1. Thông tin liên hệ cho MET Norway (`WeatherService.ContactInfo`) là trang GitHub của dự án, đúng [điều khoản của MET](https://api.met.no/doc/TermsOfService) (User-Agent nhận diện ứng dụng và có cách liên hệ). Nếu đổi repo, cập nhật `UpdateService.Repository`.
2. **Ký số** `QesktopEasy.exe` để Windows SmartScreen không cảnh báo.
3. Kiểm thử trên Windows 10 và máy cấu hình thấp.

**Phát hành phiên bản mới (GitHub làm máy chủ cập nhật):**

1. Đổi `<Version>` trong `Directory.Build.props` (ví dụ `0.9.1`) và viết `docs/release-notes/0.9.1.md` (hiện trong cửa sổ cập nhật).
2. `git commit`, rồi `git tag v0.9.1` và `git push origin main v0.9.1`.
3. GitHub Actions (`.github/workflows/release.yml`) tự chạy test, build hai bản, tạo `SHA256SUMS.txt` và đăng **Release** `v0.9.1`. Các máy đã cài sẽ thấy bản mới trong lần kiểm tra kế tiếp (tối đa 2 tuần, hoặc ngay khi bấm Kiểm tra ngay).

Nguồn cập nhật được ghi cứng trong `UpdateService.Repository` (`owner/tên-repo`). Repo phải **công khai** để ứng dụng đọc Releases không cần mật khẩu; không bao giờ nhúng token vào ứng dụng.

## Build từ mã nguồn

Yêu cầu: .NET SDK 10.0, Windows x64.

```powershell
dotnet build SimpleFences.sln -c Release
dotnet test tests/SimpleFences.Tests/SimpleFences.Tests.csproj -c Release

# Bản tự chứa, một tệp exe (không cần cài .NET)
dotnet publish src/SimpleFences.App/SimpleFences.App.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=false `
  -p:PublishReadyToRun=true -p:DebugType=none -o artifacts/QesktopEasy-0.9.0-win-x64

# Bản nhỏ, cần .NET 10 Desktop Runtime
dotnet publish src/SimpleFences.App/SimpleFences.App.csproj -c Release -r win-x64 --self-contained false -p:DebugType=none `
  -o artifacts/QesktopEasy-0.9.0-win-x64-framework-dependent
```

`dotnet publish` tự ghi `app-files.txt` (danh sách tệp mà trình cài đặt chép và trình gỡ được phép xóa). Bản tự chứa cố ý **không nén**: nén làm exe nhỏ hơn (87 MB thay vì 222 MB) nhưng tăng RAM riêng từ ~53 MB lên ~171 MB và chậm khởi động thêm ~0,3 giây (đã đo); tệp zip phát hành vẫn được nén.

**Chạy thử an toàn (sandbox):** đặt biến môi trường `QESKTOP_SANDBOX=<thư mục>` trước khi chạy. Dữ liệu, "Desktop", ảnh/video và cả bản cài thử đều nằm trong thư mục đó; không đăng ký khởi động, menu chuột phải hay phím tắt toàn cục, và ảnh chụp không được chép vào clipboard.

## Cấu trúc dự án

| Thư mục | Nội dung |
|---|---|
| `src/SimpleFences.Core` | Model, kiểm tra cấu hình, bố cục, đồ họa, widget, tự động hóa, chụp màn hình (phần logic), cài đặt (đường dẫn) |
| `src/SimpleFences.Storage` | Lưu JSON nguyên tử, sao lưu, snapshot, xuất/nhập `.qebackup`, nhật ký di chuyển |
| `src/SimpleFences.Shell` | Tích hợp Windows: lớp Desktop, icon, menu Shell, lối tắt, khay hệ thống, phím tắt, registry |
| `src/SimpleFences.Capture` | Windows Graphics Capture + Media Foundation (ảnh PNG/JPEG, video MP4) |
| `src/SimpleFences.App` | Ứng dụng WPF (MVVM): box, widget, Cài đặt, hộp thoại, điều phối, cài đặt/gỡ cài đặt |
| `tests/SimpleFences.Tests` | Kiểm thử xUnit |
| `docs/` | [Tiến độ & trạng thái tính năng](docs/progress.md), [Audit](docs/audit.md), [Kiến trúc](docs/architecture.md), [ADR](docs/adr) |
