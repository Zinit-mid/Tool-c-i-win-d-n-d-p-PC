# Thư viện bên thứ ba dùng trong PCTool

PCTool dùng các thư viện mã nguồn mở sau qua NuGet (không chép code vào dự án).

| Thư viện | Phiên bản | Giấy phép | Dùng để | Nguồn |
|---|---|---|---|---|
| PDFsharp | 6.2.4 | MIT | Gộp, tách, xoay PDF; ảnh → PDF | https://github.com/empira/PDFsharp |
| PdfPig | 0.1.16 | Apache-2.0 | Lấy chữ có sẵn trong PDF (trước khi phải OCR) | https://github.com/UglyToad/PdfPig |

Chương trình chạy riêng, KHÔNG đóng gói kèm PCTool (người dùng tự cài qua winget khi cần):
FFmpeg (bản Gyan, LGPL/GPL), Tesseract OCR (Apache-2.0) và dữ liệu tessdata_fast (Apache-2.0).

## Apache License 2.0 (PdfPig)
Copyright (c) UglyToad và những người đóng góp cho PdfPig.
Được cấp phép theo Apache License, Version 2.0: https://www.apache.org/licenses/LICENSE-2.0
Phần mềm được cung cấp "NGUYÊN TRẠNG", không có bảo đảm nào. PCTool không sửa mã nguồn của PdfPig.

## MIT License (PDFsharp)
Copyright (c) 2005-2025 empira Software GmbH, Troisdorf (Cologne Area), Germany.
Được cấp phép theo MIT License: https://opensource.org/licenses/MIT
