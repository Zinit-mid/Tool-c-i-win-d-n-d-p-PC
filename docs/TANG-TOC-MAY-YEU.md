# Tăng tốc PCTool cho máy yếu

Mục tiêu: app chạy nhanh và không làm đơ máy yếu (CPU 2 nhân/4 luồng đời cũ, RAM 4 GB, ổ HDD, Windows 10).
Mọi thay đổi vẫn theo khung Check → Finding → Fix, Chế độ an toàn vẫn có hiệu lực, không thêm thư viện/NuGet nào.

## Đo hiệu năng
- `PCTool.Core/Perf/PerfTimer.cs`: mỗi tác vụ ghi một dòng `[ĐO] tên: thời gian, RAM app ... (đỉnh ...)` vào nhật ký. Chỉ ghi trên máy.
- Điểm đo: mở app, mở trang (lần đầu / lần sau), từng phép trong Quét lỗi máy, mọi việc sửa qua FixExecutor, quét rác,
  file trùng, dung lượng ổ, OCR, công cụ PDF, mở PDF, quét phần mềm, quét driver, thông số phần cứng, báo cáo máy.
- Lúc mở app, nhật ký ghi cấu hình máy và trạng thái Chế độ máy yếu.

## Xếp hạng máy (`MachineProfile`)
- **Yếu** nếu có ít nhất 1: RAM dưới 6 GB · ổ hệ thống HDD · CPU ≤ 2 luồng · CPU ≤ 4 luồng và RAM dưới 8 GB.
- **Mạnh** nếu đủ: CPU ≥ 8 luồng · RAM ≥ 15 GB · ổ hệ thống SSD. Còn lại **Trung bình**. Không rõ loại ổ thì không xếp Mạnh.

## Chế độ máy yếu (`WorkPlan`)
Công tắc "Máy yếu" trên thanh trên cùng: Tự động (bật khi máy Yếu) / Luôn bật / Tắt. Khi bật:
- Chương trình phụ (FFmpeg, Tesseract, PowerShell và DISM/robocopy/oscdimg do nó gọi) chạy ưu tiên "dưới bình thường";
  Windows 10 2004+ còn bật EcoQoS cho tiến trình con trực tiếp. Không đổi gì vĩnh viễn.
- Quét ổ (dọn rác, file trùng, dung lượng ổ) chạy ở chế độ nền của Windows (ưu tiên đọc đĩa thấp), 1 luồng.
- Quét lỗi máy chạy lần lượt; báo cáo máy chạy 2 phần cùng lúc; Tesseract 1 luồng; FFmpeg chừa 1 luồng CPU.
- robocopy sao lưu: `/MT:2` khi ổ hệ thống là HDD, 4 khi máy yếu, 8 khi bình thường.

## Đã tối ưu
| # | Tác vụ | Thay đổi |
|---|---|---|
| 1 | Mở app | Trang chỉ được tạo khi mở lần đầu (trước đây tạo cả 28 trang lúc mở app) |
| 2 | Mở app | Bật ReadyToRun khi publish (TieredPGO mặc định đã bật). Vẫn giữ nén exe để file tải cập nhật không to lên nhiều |
| 3 | Nhật ký | Giữ file log mở thay vì mở/đóng mỗi dòng; ô nhật ký cập nhật 4 lần/giây, giữ ~200.000 ký tự; "Lưu nhật ký" lưu cả file log hôm nay |
| 4 | Dọn rác | Chạy thử chỉ liệt kê 20 file đầu mỗi mục |
| 5 | Dọn rác | Lấy dung lượng ngay khi duyệt thư mục, không đọc lại thông tin từng file |
| 6 | File trùng | Lọc 3 tầng: cùng dung lượng → 64 KB đầu + cuối → mới băm SHA256 toàn bộ; có tiến độ |
| 7 | Dung lượng ổ | SSD: quét song song có giới hạn; HDD/máy yếu: lần lượt; có tiến độ |
| 8 | Video | Dò bộ mã hóa phần cứng dùng được thật (NVENC → QSV → AMF, mã hóa thử 0,2 giây ra null), lỗi thì tự chạy lại bằng CPU; libx264 `-threads` theo máy. Ghép/cắt nhanh `-c copy` giữ nguyên |
| 9 | OCR | Vẽ – đọc – xóa từng trang PDF (trước đây vẽ hết rồi mới đọc), hiện kết quả dần; Tesseract 1 luồng trên máy yếu |
| 10 | PDF | Ghi cảnh báo khi file > 200 MB (PDFsharp nạp cả file vào RAM) |
| 11 | Gỡ phần mềm | Đọc Registry trực tiếp bằng .NET thay cho PowerShell (lỗi thì quay về PowerShell) |
| 12 | Quét lỗi máy | Máy không yếu: 2–3 phép kiểm tra chạy cùng lúc |
| 13 | Báo cáo máy | 4 phần chạy cùng lúc; dùng lại thông số phần cứng đã đọc trong 10 phút |
| 14 | Tạo ISO | DISM/robocopy/oscdimg ưu tiên thấp khi máy yếu (qua PowerShell). Không đổi mức nén `/Compress:max` |
| 15 | Sao lưu | `/MT` theo loại ổ |
| 16 | Chung | Chế độ máy yếu như trên |
| 8b | Video | Báo % tiến độ khi cắt/ghép (FFmpeg `-progress`). Trước khi ghép nhanh đọc định dạng từng file bằng ffprobe; khác nhau thì hỏi: mã hóa lại / vẫn ghép nhanh / hủy |
| 17 | OCR | PDF có sẵn chữ (xuất từ Word, web...) lấy chữ luôn bằng PdfPig (Apache-2.0), không vẽ trang và không chạy Tesseract; trang quét/chụp vẫn OCR. Tắt được bằng tick "PDF có sẵn chữ thì lấy luôn" |

## Chưa làm / cố ý không làm
- Không tắt nén exe (tải cập nhật sẽ to gấp đôi); cần số đo thật trước khi quyết.
- Repo đã xem nhưng không tích hợp: FFMpegCore (app đã tự gọi FFmpeg đủ dùng), PDFtoImage và charlesw/tesseract (thêm thư viện gốc nặng vài chục MB), ChrisTitusTech/winutil (PowerShell, chỉ học ý tưởng), các repo GPL/AGPL (chỉ học cách gọi API Windows), Winapp2 (giấy phép CC-BY-SA).
- Không "dọn RAM", không xóa Prefetch, không tắt SysMain, không sửa registry "tăng tốc".

## Checklist thử trên máy yếu (Win 10, 4 GB RAM, HDD)
1. Cập nhật PCTool lên bản mới nhất, đóng hẳn rồi mở lại. Đợi 10 giây.
2. Mở "Nhật ký thao tác": phải có dòng `Cấu hình máy: ... → máy Yếu` và `Chế độ máy yếu: BẬT`.
3. Mở lần lượt 5 trang bất kỳ, rồi mở lại 1 trang đã mở. Giao diện không được đơ quá 2 giây.
4. Dọn dẹp rác: bấm Quét, rồi chạy thử. Trong lúc chạy, thử kéo cửa sổ: phải kéo được.
5. Dọn thư mục thông minh: quét file trùng thư mục Downloads; thấy chữ tiến độ thay đổi.
6. Gỡ phần mềm cứng đầu: bấm đọc danh sách, phải ra trong vài giây và đủ các app như trước.
7. Quét lỗi máy, Báo cáo & bản quyền: chạy hết, không báo lỗi lạ.
8. Video: cắt 1 đoạn có mã hóa lại; nhật ký ghi "Mã hóa video sẽ dùng: ...". Trong lúc chạy mở trình duyệt vẫn mượt.
8b. Ghép 2 video khác độ phân giải với ô "ghép nhanh" đang tick: phải hiện hộp hỏi; dòng trạng thái hiện %.
9. OCR 1 file PDF 3–5 trang: chữ hiện dần từng trang.
9b. OCR 1 PDF xuất từ Word: xong trong vài giây, trạng thái ghi "lấy chữ có sẵn trong PDF", dấu tiếng Việt đúng. Bỏ tick rồi đọc lại thì chạy OCR như cũ.
10. Đổi công tắc "Máy yếu" sang Tắt rồi Tự động: nhật ký ghi lại trạng thái mới.
11. Bấm "Lưu nhật ký ra file..." và gửi file đó (các dòng `[ĐO]` là số đo).
