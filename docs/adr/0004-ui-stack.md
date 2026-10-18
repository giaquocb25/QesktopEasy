# ADR 0004 — Ngăn xếp giao diện

- Trạng thái: Đã chấp nhận
- Ngày: 2026-10-17

## Quyết định

- WPF trên .NET 10, MVVM với **CommunityToolkit.Mvvm** (`ObservableObject`, `[ObservableProperty]`,
  `[RelayCommand]`). Lý do: thư viện chính thức của .NET Foundation, không phụ thuộc runtime nặng,
  sinh mã lúc build, giảm mã lặp.
- Cửa sổ Settings/hộp thoại: **Fluent theme có sẵn của WPF** (`Window.ThemeMode`, .NET 9+). Không thêm
  thư viện UI bên thứ ba. API còn gắn nhãn experimental (`WPF0001`) nên được bật có chủ đích và có thể tắt
  mà giao diện vẫn dùng được.
- Box trên Desktop: style tự viết, tối giản (không dùng Fluent theme) để kiểm soát hiệu năng và độ trong suốt.
- Menu (box, khay, chuột phải trên mục): **menu Win32 gốc** (`TrackPopupMenuEx`) để đồng nhất với menu Shell
  của Windows và đóng đúng cách khi nhấp ra ngoài dù box không được kích hoạt.
- Icon khay: tự cài bằng `Shell_NotifyIcon` (khoảng 150 dòng) thay vì kéo cả WinForms vào tiến trình.
- Bản địa hóa: `Strings.resx` (tiếng Việt là ngôn ngữ trung tính) + markup extension `{loc:Tr Key}`.
  Thêm tiếng Anh = thêm `Strings.en.resx`. Có unit test bảo đảm mọi khóa được dùng đều tồn tại.
- Font icon: `Segoe Fluent Icons` (Windows 11) dự phòng `Segoe MDL2 Assets` (Windows 10).
