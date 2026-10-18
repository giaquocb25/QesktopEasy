# ADR 0002 — Mỗi box là một thư mục thật nằm trong Desktop

- Trạng thái: Đã chấp nhận
- Ngày: 2026-10-17

## Bối cảnh

Với ADR 0001, box tự hiển thị nội dung. Nếu mục vẫn nằm trên Desktop thì nó hiển thị hai lần
(icon của Explorer và ô trong box). Các lựa chọn:

| Lựa chọn | Đánh giá |
|---|---|
| Đặt thuộc tính *Hidden* cho file trên Desktop | Sửa thuộc tính file của người dùng; người bật "Hiện file ẩn" vẫn thấy; dễ quên khôi phục |
| Chỉ lưu tham chiếu, để file nguyên chỗ | Không giảm lộn xộn — mất mục đích chính |
| Di chuyển vào `%LOCALAPPDATA%` | Có thể khác ổ ⇒ copy + xóa, không nguyên tử; file "biến mất" khỏi vùng sao lưu Desktop/OneDrive |
| **Di chuyển vào `<Desktop>\SimpleFences\Box_<id>`** | Cùng ổ ⇒ đổi tên nguyên tử; vẫn trong vùng sao lưu Desktop; người dùng tìm thấy được |

## Quyết định

- Thư mục gốc: `<Desktop của người dùng>\SimpleFences\` (thuộc tính *Hidden*, có file giải thích).
  Mỗi box có thư mục `Box_<8 ký tự hex>`; tên thư mục không đổi khi đổi tên box (tránh lỗi khi file bên trong đang mở).
- Nội dung box = các mục cấp 1 trong thư mục box (bỏ qua mục *Hidden*/*System*).
- Thêm mục:
  - Nguồn là Desktop của người dùng **và cùng ổ** ⇒ di chuyển (đổi tên). Thực hiện đồng bộ trong `Drop`
    trước khi trả kết quả cho nguồn kéo, và trả `DROPEFFECT_NONE` (giao thức *optimized move*) để Explorer
    không tự xóa gì.
  - Nguồn khác (thư mục khác, ổ khác, Public Desktop, box khác thuộc ứng dụng thì di chuyển giữa box) ⇒
    nguồn ngoài được tạo shortcut `.lnk`; file gốc giữ nguyên.
- Không bao giờ ghi đè: dùng `File.Move(..., overwrite: false)`/`Directory.Move`; trùng tên ⇒ `Tên (2).ext`;
  nếu đích xuất hiện giữa lúc lập kế hoạch và thực hiện thì tính lại tên.
- Không bao giờ xóa file: xóa box ⇒ đưa nội dung về Desktop trước; thư mục chỉ bị xóa khi đã rỗng.
- Lỗi từng mục (đang mở, thiếu quyền, không tồn tại, khác ổ) được báo lại, không dừng cả lô.
- Ghi nhật ký `moves.log` cho mọi di chuyển.
- Khi khởi động: thư mục `Box_*` không thuộc box nào và còn nội dung ⇒ tạo box "Khôi phục" hiển thị nó.

## Hệ quả

- (+) Không có trạng thái copy dở dang; khôi phục chỉ là đổi tên ngược lại.
- (−) Đường dẫn file Desktop thay đổi: shortcut/tài liệu khác trỏ tới file đó có thể hỏng. Được thông báo rõ
  ở lần chạy đầu, trong Settings và README; *Restore All Items to Desktop* luôn có sẵn.
- (−) Người dùng bật "Hiện mục ẩn" sẽ thấy thư mục `SimpleFences` mờ trên Desktop.
