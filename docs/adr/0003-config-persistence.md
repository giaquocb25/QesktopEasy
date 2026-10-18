# ADR 0003 — Lưu cấu hình: JSON cục bộ, ghi nguyên tử, có bản sao và migration

- Trạng thái: Đã chấp nhận
- Ngày: 2026-10-17

## Quyết định

- Vị trí: `%LOCALAPPDATA%\SimpleFences\` (`config.json`, `config.json.bak`, `snapshots\`, `logs\`, `moves.log`).
- Định dạng: JSON qua `System.Text.Json` với source generator (không reflection lúc chạy, khởi động nhanh).
- Ghi:
  1. Serialize vào bộ nhớ.
  2. Ghi `config.json.tmp` với `FileOptions.WriteThrough`, `Flush(true)`.
  3. `File.Replace(tmp, config.json, config.json.bak)` (hoặc `File.Move` nếu chưa có file).
  Đóng ứng dụng đột ngột ở bất kỳ bước nào vẫn còn ít nhất một bản hợp lệ.
- Đọc theo thứ tự `config.json` → `config.json.bak` → mặc định. File không đọc được được đổi tên
  `config.corrupt-yyyyMMdd-HHmmss.json` và người dùng được thông báo.
- `schemaVersion` (hiện là 1). `ConfigMigrator` nâng cấp từng bước trên `JsonNode`. File có phiên bản mới hơn
  ứng dụng: không ghi đè, chạy với cấu hình mặc định ở chế độ chỉ đọc và cảnh báo.
- Sau khi đọc, `ConfigValidator` kẹp mọi giá trị về khoảng hợp lệ, loại ID trùng, sửa tên thư mục không hợp lệ.
- Lưu có debounce 600 ms; lưu đồng bộ khi thoát, khi Windows đăng xuất/tắt máy (`SessionEnding`).
- Snapshot là bản sao cấu hình bố cục kèm tên và thời gian; giới hạn số snapshot tự động.
  Export/Import dùng cùng định dạng, có validate và xem trước.

## Hệ quả

- (+) Không cần thư viện cơ sở dữ liệu; file đọc được bằng mắt thường.
- (+) Không có telemetry hay mạng.
- (−) Ghi toàn bộ file mỗi lần lưu — chấp nhận được vì cấu hình chỉ vài KB.
