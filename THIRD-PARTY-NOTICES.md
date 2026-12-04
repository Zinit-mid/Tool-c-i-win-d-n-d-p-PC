# Thư viện bên thứ ba dùng trong PCTool

PCTool dùng các thư viện mã nguồn mở sau qua NuGet (không chép code vào dự án).

| Thư viện | Phiên bản | Giấy phép | Dùng để | Nguồn |
|---|---|---|---|---|
| PDFsharp | 6.2.4 | MIT | Gộp, tách, xoay PDF; ảnh → PDF | https://github.com/empira/PDFsharp |
| PdfPig | 0.1.16 | Apache-2.0 | Lấy chữ có sẵn trong PDF (trước khi phải OCR) | https://github.com/UglyToad/PdfPig |
| Velopack | 1.2.161 | MIT | Cài đặt (Setup.exe, Portable.zip) và cập nhật chỉ tải phần thay đổi | https://github.com/velopack/velopack |

Chương trình chạy riêng, KHÔNG đóng gói kèm PCTool (người dùng tự cài qua winget khi cần):
FFmpeg (bản Gyan, LGPL/GPL), Tesseract OCR (Apache-2.0) và dữ liệu tessdata_fast (Apache-2.0).

## Apache License 2.0 (PdfPig)
Copyright (c) UglyToad và những người đóng góp cho PdfPig.
Được cấp phép theo Apache License, Version 2.0: https://www.apache.org/licenses/LICENSE-2.0
Phần mềm được cung cấp "NGUYÊN TRẠNG", không có bảo đảm nào. PCTool không sửa mã nguồn của PdfPig.

## MIT License (Velopack)
Copyright (c) Velopack Ltd. và những người đóng góp.
Được cấp phép theo MIT License: https://opensource.org/licenses/MIT

## MIT License (PDFsharp)
Copyright (c) 2005-2025 empira Software GmbH, Troisdorf (Cologne Area), Germany.
Được cấp phép theo MIT License: https://opensource.org/licenses/MIT

## Dữ liệu lấy từ dự án khác

| Dự án | Giấy phép | Lấy gì | Nằm ở |
|---|---|---|---|
| Win11Debloat (Raphire) | MIT | Danh sách tên gói app rác cài sẵn (bản `Config/Apps.json`, chỉ các app chọn sẵn và đánh giá "safe"; đã bỏ bớt vài app) | `PCTool.Core/Uninstall/BloatCatalog.cs` |

Ý tưởng tham khảo, không chép code: Autoruns (Sysinternals) cho các nơi app tự chạy khi bật máy.
Ý tưởng tham khảo, không chép code: File Locksmith trong Microsoft PowerToys (MIT, https://github.com/microsoft/PowerToys) cho cách dùng Restart Manager tìm app đang giữ file (`PCTool.Core/Stubborn/FileLockers.cs`).
Ý tưởng tham khảo, không chép code: CrystalDiskInfo (hiyohiyo, MIT, https://github.com/hiyohiyo/CrystalDiskInfo) cho các chỉ số sức khỏe ổ nên xem; PCTool đọc qua Get-StorageReliabilityCounter có sẵn của Windows, không dùng driver (`PCTool.Core/Hardware/DiskHealth.cs`).
Ý tưởng tham khảo, không chép code: UniGetUI (Devolutions, MIT, https://github.com/Devolutions/UniGetUI) cho cách đọc bảng kết quả `winget upgrade` (`PCTool.Core/AppInstaller/AppUpgrade.cs`).

## MIT License (Win11Debloat)
Copyright (c) 2020 Raphire (https://github.com/Raphire)

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
