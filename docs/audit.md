# Audit — trạng thái thực tế trước khi nâng cấp thành Qesktop Easy

Ngày: 2026-10-18. Mã nguồn tách từ bản cá nhân (Ngăn Nắp 0.2.1, trước đó là SimpleFences 0.1) sang thư mục riêng `QesktopEasy`. Tên mã trong mã nguồn vẫn là `SimpleFences.*`.

## 1. Kiến trúc hiện có

| Project | Vai trò | Quy mô |
|---|---|---|
| `SimpleFences.Core` (net10.0, không phụ thuộc UI) | Model cấu hình, kiểm tra/sửa cấu hình, bố cục và bắt dính, sắp xếp (kể cả thứ tự tùy ý), lập kế hoạch → thực hiện thao tác tệp an toàn, ẩn biểu tượng | 21 tệp, ~2.600 dòng |
| `SimpleFences.Storage` | JSON nguyên tử (tmp → File.Replace → `.bak`), đọc dự phòng primary → bak → lastgood → mặc định, migration theo `schemaVersion`, snapshot, xuất/nhập, nhật ký di chuyển | 8 tệp, ~600 dòng |
| `SimpleFences.Shell` (net10.0-windows) | Win32/COM: lớp Desktop (z-order ngay trên cửa sổ Desktop, không lấy focus), icon Shell, menu chuột phải thật, kéo thả OLE, lối tắt, khay hệ thống, phím tắt, registry, Task Scheduler | 22 tệp, ~3.500 dòng |
| `SimpleFences.App` (WPF, MVVM với CommunityToolkit.Mvvm) | Cửa sổ box, Cài đặt, hộp thoại, điều phối, đa ngôn ngữ vi/en | 31 tệp C# + 18 XAML, ~6.800 dòng |
| `tests/SimpleFences.Tests` (xUnit) | 181 test | ~2.300 dòng |

Phụ thuộc bên ngoài: chỉ `CommunityToolkit.Mvvm` (MIT). Không có telemetry, không có kết nối mạng.

Quyết định thiết kế giữ lại (xem `docs/adr/`): box là cửa sổ WPF cấp cao neo ngay trên cửa sổ Desktop (không nhúng vào Explorer, không hook toàn cục); nội dung box là thư mục thật, cùng ổ với Desktop; mọi thao tác tệp đi qua lập kế hoạch → xem trước → thực hiện, không bao giờ ghi đè hay xóa.

## 2. Chức năng đã hoàn thành và mức kiểm chứng

| Chức năng | Mức kiểm chứng |
|---|---|
| Box: tạo, di chuyển/đổi kích thước có bắt dính, thu gọn, đổi tên, xóa không mất tệp | Unit test + runtime sandbox + **dùng thật** (log Ngăn Nắp: 9 box tạo, 1 box xóa) |
| Kéo thả Desktop ↔ box ↔ Explorer, menu chuột phải Shell | PoC + **dùng thật** (moves.log: 3 Move, 6 CopyFile) |
| Ẩn biểu tượng thay vì di chuyển, ẩn hoàn toàn (System), Desktop dùng chung qua 1 lần UAC | 23 unit test + **dùng thật** (43 lần ẩn, 6 lần nâng quyền thành công, 4 lần hiện lại) |
| Sắp xếp tùy ý bằng kéo icon | 24 unit test + **dùng thật** (1 lần) |
| Lưu cấu hình nguyên tử, snapshot, xuất/nhập, phục hồi khi hỏng | Unit test |
| Khởi động cùng Windows qua Task Scheduler | Unit + integration test (tạo/xóa tác vụ thật không cần admin) |
| Đa ngôn ngữ vi/en, đổi tức thì | Unit test + render |
| Khôi phục khi Explorer khởi động lại, đổi màn hình, thức dậy | Mô phỏng sự kiện; **chưa** gặp thật trong log (0 lần TaskbarCreated, 4 lần đổi màn hình xử lý không lỗi) |

Log Ngăn Nắp trên máy phát triển (15 lần khởi động, 14 lần thoát sạch): **0 WARN, 0 ERROR**.

## 3. Điểm yếu và rủi ro kỹ thuật (cần xử lý khi nâng cấp)

1. **Hai lớp "ôm việc"**: `BoxCoordinator` (~1.300 dòng) và `AppController` (~950 dòng). Thêm widget, chụp màn hình, gợi ý… vào thẳng hai lớp này sẽ khó bảo trì. → Mỗi tính năng mới là một module riêng (thư mục + interface nhỏ), `AppController` chỉ nối dây.
2. **`GlobalSettings` phẳng**: mọi tùy chọn nằm chung một lớp. → Nhóm theo tính năng (`Graphics`, `Widgets`, `Capture`, `Suggestions`…) và nâng `schemaVersion` có migration.
3. **Mọi box là cửa sổ layered (`AllowsTransparency`)**: mỗi lần vẽ lại, WPF phải chép khung hình GPU → CPU (`UpdateLayeredWindow`). Trên GPU tích hợp yếu đây là chi phí lớn nhất khi rê chuột/animation. → Mức đồ họa Low dùng cửa sổ thường (không layered), nền đặc.
4. **Không có hiệu ứng chuyển động / đổ bóng / nền mờ**: giao diện đẹp nhưng "phẳng". → Medium/High trong Phase 1.
5. **Cài đặt 4 trang phẳng**, chưa tách cơ bản/nâng cao; người không rành sẽ thấy nhiều thuật ngữ (thuộc tính System, UAC…). → Phase 2.
6. **Không có trình cài đặt/gỡ cài đặt**: phát hành dạng zip. Gỡ app mà chưa "đưa về Desktop" sẽ để lại tệp trong thư mục ẩn hoặc biểu tượng bị ẩn. → Phase 6: trình cài đặt theo người dùng, gỡ cài đặt tự đưa mọi thứ về Desktop.
7. **Tệp exe tự chứa 143 MB**: tạo tiến trình lúc vừa khởi động máy chậm (đo 4,6 s trên máy phát triển). Đã giảm tác động bằng khởi động qua Task Scheduler. Chưa thể cắt (WPF không hỗ trợ trimming).
8. **Chưa kiểm thử Windows 10, nhiều màn hình khác DPI, máy cấu hình thấp thật** (không có máy/VM). → Ghi rõ trong giới hạn; đo mô phỏng bằng giới hạn số luồng CPU.
9. Phím tắt mặc định `Ctrl+Alt+D` có thể xung đột (đã xử lý: báo "đang được dùng" và cho đổi).

## 4. Hiệu năng nền tảng (đo trước khi nâng cấp)

Bản Release tự chứa, sandbox, Windows 11 build 26300, CPU 16 luồng. "RAM" = private working set (cột "Bộ nhớ" của Task Manager).

| Cấu hình | RAM | Private bytes | Working set | CPU nhàn rỗi 30 s | Khởi động | Luồng | GDI/USER |
|---|---|---|---|---|---|---|---|
| 4 box × 10 mục | 50,8 MB | 86,3 MB | 155,6 MB | 125 ms | 0,90 s | 17 | 87/34 |
| 8 box × 20 mục | 67,7 MB | 109,7 MB | 175,0 MB | 0 ms | 0,74 s | 18 | 127/46 |
| 4 box × 10 mục, giới hạn 2 luồng CPU | 48,6 MB | 86,8 MB | 152,9 MB | 62 ms | 0,73 s | 16 | 87/34 |

Không có vòng lặp thăm dò: theo dõi tệp bằng `FileSystemWatcher` (có debounce), giữ lớp Desktop bằng sự kiện WinEvent + hẹn giờ ngắn chỉ sau sự kiện.

## 5. Kế hoạch nâng cấp

Theo thứ tự yêu cầu, mỗi phase build + test + đo trước khi sang phase sau:

1. **Audit & hiệu năng**: tài liệu này; Graphics Presets (Low/Medium/High + giảm hoạt ảnh/trong suốt/khi dùng pin + cài đặt đề xuất).
2. **Trải nghiệm cốt lõi**: onboarding, Cài đặt cơ bản/nâng cao, khay hệ thống, Quick Actions, sao lưu đầy đủ.
3. **Widget**: kiến trúc chung; Đồng hồ, Ghi chú, Nhắc hẹn, Thời tiết (sau khi đánh giá điều khoản nguồn dữ liệu).
4. **Tự động hóa Desktop**: gợi ý tạo box, dọn Desktop, Quick Launcher, profile, Focus/Laptop mode.
5. **Chụp màn hình & quay màn hình**: PoC Windows Graphics Capture + mã hóa MP4 trước khi làm tính năng.
6. **Sẵn sàng phát hành**: cài đặt/gỡ cài đặt, nâng cấp cấu hình, quyền riêng tư, DPI, đo cấu hình thấp, README, bản x64.

Ranh giới module mới (trong cùng 4 project, tránh thêm framework):

| Module | Vị trí |
|---|---|
| Graphics Presets (chính sách) | `Core/Graphics` |
| Widget (model, lịch, ghi chú, nhắc hẹn, phân loại gợi ý, dọn Desktop, profile) | `Core/Widgets`, `Core/Notes`, `Core/Reminders`, `Core/Suggestions`, `Core/Cleanup` |
| Lưu dữ liệu ghi chú/nhắc hẹn/gợi ý | `Storage` (cùng cơ chế ghi nguyên tử) |
| Chụp ảnh, trạng thái thông báo, nền Desktop | `Shell` |
| Quay màn hình (WinRT: Windows.Graphics.Capture) | project riêng `SimpleFences.Capture`, chỉ nạp khi dùng |
| Giao diện từng tính năng | `App/Features/<Tên>` |
