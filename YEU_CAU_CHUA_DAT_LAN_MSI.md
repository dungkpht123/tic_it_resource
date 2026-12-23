# Các yêu cầu chưa đạt của TIC IT Resource Management

Tài liệu giao việc cho Claude Code · Mốc đối chiếu mã nguồn và WiX **1.2.22** · 23/12/2026

## Lệnh giao việc cho Claude Code

> Đọc toàn bộ tài liệu này, đối chiếu với mã mới nhất rồi thực hiện lần lượt từ P0 đến P2. Bắt đầu bằng kiểm thử tái hiện lỗi khôi phục tệp ở P0-01. Sửa mã, thêm kiểm thử hồi quy và chạy kiểm thử sau từng mục. Với chức năng đã có, kiểm chứng trước khi sửa. Khi một mục cần máy Windows thử nghiệm hoặc thiết bị mạng chưa có, ghi rõ phần còn thiếu và tiếp tục các mục độc lập. Cuối mỗi đợt, cập nhật trạng thái, bằng chứng kiểm thử và cách hoàn tác trong phần nhật ký cuối tệp.

## Phạm vi đã thống nhất

- **IT** vận hành Dashboard, API và PostgreSQL trên máy chủ nội bộ có địa chỉ LAN ổn định. IT quản lý máy, chính sách mạng, loại tệp, mật khẩu mở khóa và lịch sử.
- **Nhân viên** nhận bộ cài Agent MSI trực tiếp từ IT. Sau khi cài bằng quyền Windows phù hợp, dịch vụ tự chạy, tự kết nối và nhận chính sách. Nhân viên chỉ dùng cửa sổ chọn tệp và nhập mã IT cấp. Không cần tài khoản web.
- Hệ thống quản lý theo máy. IT gán tên nhân viên cho máy. Tên gán thủ công không xác minh được người đang ngồi trước máy dùng chung.
- Tổng lưu lượng gồm cả LAN. Việc máy chủ IT tạm dừng trong khi máy nhân viên vẫn truy cập được các máy LAN khác là tình huống bắt buộc phải thử.
- Không đưa AWS, cổng tải công khai, tài khoản nhân viên trên Dashboard, phân quyền nhiều cấp, đọc tin nhắn hay thu thập nội dung tệp vào đợt này.

### Cách đọc danh sách

| Ký hiệu | Cách xử lý |
|---|---|
| P0 | Ưu tiên tránh mất dữ liệu, cấp quyền sai và bỏ lọt tệp hạn chế. |
| P1 | Hoàn thiện quản lý máy, báo cáo, mạng LAN và nâng cấp MSI. |
| P2 | Hoàn thiện giới hạn tải xuống theo khả năng của hạ tầng thực tế. |
| Sửa | Có vấn đề cụ thể trong mã tại mốc đối chiếu. Viết kiểm thử tái hiện trước. |
| Hoàn thiện | Đã có một phần hoặc thiếu chức năng. Giữ phần đang hoạt động. |
| Kiểm chứng | Đã có mã xử lý. Chỉ sửa nếu kết quả kiểm thử cho thấy còn lỗi. |

Đánh dấu `[x]` khi có bằng chứng đạt tiêu chí của mục. Nếu chỉ chạy được mô phỏng, ghi **Đạt mô phỏng, chờ thử trên máy** và để trống ô nghiệm thu thực tế.

## Những thay đổi cần giữ của bản 1.2.22

| Vị trí | Đã có trong mã | Cần xác minh |
|---|---|---|
| [DownloadMonitor.cs](windows-agent/Agent.Worker/DownloadMonitor.cs) | Quyết định giữ tệp trước khi gửi sự kiện. Truy vấn quyền có thời gian chờ 3 giây. | Khi máy chủ chậm hoặc tắt, tệp có thể được mở trước lúc di chuyển hay không. |
| [FileGateService.cs](windows-agent/Agent.Worker/FileGateService.cs) | `SendMissingRequests` gửi lại yêu cầu thiếu `RequestId` sau khoảng một phút. | Khởi động lại, giữ đúng nguồn tệp, không tạo trùng, không để một lỗi chặn cả hàng đợi. |
| [NetworkOutbox.cs](windows-agent/Agent.Worker/NetworkOutbox.cs) và [Worker.cs](windows-agent/Agent.Worker/Worker.cs) | Lưu và gửi bù mẫu mạng qua `/api/agent/network/batch`, gộp theo khoảng 5 phút, giữ tối đa 14 ngày. | Mất phản hồi, gửi lại, tắt đột ngột, qua ngày và tính tổng theo ứng dụng. |
| [NetworkControls.vue](frontend/src/NetworkControls.vue) | Đã có ô gán tên nhân viên, mức tải lên, ngưỡng cảnh báo và nút chặn/mở mạng. | Tên hiển thị đúng trong lịch sử. Chính sách được Agent xác nhận và có tác dụng thực tế. |

Các kết quả thử ở bản trước chỉ dùng để lập ca kiểm thử hồi quy. Sự hiện diện của tệp MSI trong dự án không xác nhận phiên bản đã cài trên từng máy.

## P0 · Bảo toàn tệp và kiểm soát quyền

### P0-01 · Sửa lỗi mất tệp khi khôi phục

**Sửa** trong [FileGateService.cs](windows-agent/Agent.Worker/FileGateService.cs), [DownloadMonitor.cs](windows-agent/Agent.Worker/DownloadMonitor.cs) và [QuarantineStore.cs](windows-agent/Agent.Worker/QuarantineStore.cs).

Hiện `Restore` và `ReleaseAllowedFiles` có thể xóa tệp đích. Khi `Restore` gặp lỗi, bên gọi vẫn đánh dấu đã duyệt rồi loại mục khỏi danh sách chờ.

- [ ] Dùng chung một quy trình khôi phục cho mở khóa bằng mã và thay đổi danh sách đuôi được phép. Giữ nguyên tệp đã có, chọn tên mới an toàn khi trùng và hiển thị đường dẫn thực tế.
- [ ] Tách trạng thái IT đã duyệt khỏi trạng thái Agent đã khôi phục. Kiểm tra tệp đích, kích thước và SHA-256 nếu có trước khi xác nhận thành công. Khi lỗi, giữ bản cách ly và thông tin để thử lại.
- [ ] Cập nhật hàng đợi cục bộ an toàn khi nhiều tệp đến cùng lúc. Bảo vệ cả chuỗi đọc, sửa, ghi. Sau khi khởi động lại, đối chiếu tệp cách ly với danh sách chờ để phát hiện bản ghi thiếu hoặc tệp thất lạc.

**Nghiệm thu** — Dùng hai tệp cùng tên có nội dung khác nhau. Sau khi mở khóa, cả hai còn nguyên nội dung. Thử thêm trường hợp đích đang bị khóa, thiếu quyền, hết chỗ, thiếu bản cách ly và dịch vụ dừng giữa chừng. Không báo thành công giả, không xóa dữ liệu để xử lý lỗi.

### P0-02 · Hoàn thiện kiểm soát tệp khi máy chủ IT mất kết nối

**Hoàn thiện và kiểm chứng** trong [DownloadPolicy.cs](windows-agent/Agent.Worker/DownloadPolicy.cs), [DownloadMonitor.cs](windows-agent/Agent.Worker/DownloadMonitor.cs) và [FileGateService.cs](windows-agent/Agent.Worker/FileGateService.cs).

- [ ] Dừng việc tự xóa `DownloadRestrictions` của trình duyệt khi Agent khởi động, chạy định kỳ hoặc dừng. Bảo toàn chính sách do IT hay công cụ khác quản lý.
- [ ] Lưu phiên bản chính sách tệp hợp lệ gần nhất qua lần khởi động lại. Phân biệt danh sách cho phép rỗng do IT chủ động đặt với lần khởi tạo đầu tiên. Không tự thêm lại các đuôi IT đã bỏ khi backend khởi động lại.
- [ ] Khi chưa có chính sách hợp lệ, báo rõ trạng thái chờ cấu hình. Với tệp thuộc diện kiểm soát, thực hiện giữ cục bộ trước các cuộc gọi mạng có thể chậm. Nếu máy chủ không phản hồi, giữ tệp và hàng đợi qua lần khởi động lại.
- [ ] Gán mã ổn định cho từng lần phát hiện. Gửi lại cùng mã khi mất kết nối, giữ nguyên nguồn và thời điểm ban đầu. Backend chống trùng theo máy và mã sự kiện. Hai lần tải cùng đường dẫn có thể là hai tệp khác nhau.
- [ ] Kiểm chứng riêng khả năng **ngăn mở trước khi được duyệt**. `FileSystemWatcher` phát hiện sau khi tệp xuất hiện. Nếu còn khoảng thời gian mở được tệp, ghi rõ phạm vi chỉ cách ly sau tải. Với nguồn cần chặn từ đầu, triển khai chính sách trình duyệt hoặc cơ chế Windows được hỗ trợ trong môi trường thử nghiệm, có cách hoàn tác và bằng chứng riêng cho từng nguồn.

**Nghiệm thu** — Mô phỏng API chậm, mất kết nối, trả lỗi và mất phản hồi sau khi đã lưu. Khởi động lại Agent khi máy chủ vẫn tắt. Khi kết nối lại, mỗi tệp có đúng một yêu cầu, tự đồng bộ và mở khóa được. Thử mở ngay tệp mẫu vô hại trong lúc tải xong. Ghi tách biệt kết quả chặn trước khi mở và kết quả cách ly sau tải.

### P0-03 · Sửa phạm vi mở khóa bằng mã IT

**Sửa và kiểm chứng** trong [modules.ts](backend/src/modules.ts), [PromptForm.cs](windows-agent/Agent.Prompt/PromptForm.cs), [PendingStore.cs](windows-agent/Agent.Prompt/PendingStore.cs) và [QuarantineStore.cs](windows-agent/Agent.Worker/QuarantineStore.cs).

- [ ] Giữ cơ chế mã dùng một lần, hạn hiện tại 5 giờ. Kiểm tra đúng máy, đúng yêu cầu đang chờ, đúng danh sách nhân viên đã chọn. Từ chối danh sách rỗng, thiếu hoặc chứa yêu cầu máy khác. Thông báo cập nhật với phiên bản Prompt cũ gửi thiếu danh sách.
- [ ] Xử lý kiểm tra, tiêu thụ mã, duyệt đúng tập tệp và ghi nhật ký trong một giao dịch. Hai lần gửi đồng thời chỉ được thành công một lần. Hạn chế số lần nhập sai, không ghi mã hoặc mật khẩu vào log.
- [ ] Khi API đã duyệt, Prompt hiển thị đang khôi phục. Chỉ hiển thị thành công sau xác nhận của Agent. Nếu khôi phục thất bại, cho phép thử lại thao tác đã được duyệt mà không tiêu thụ thêm mã.
- [ ] Phân biệt mở khóa một lần và ngoại lệ lâu dài do IT cấp. Rà soát `allowed.json` và `/agent/file-requests/check`. Đề xuất mặc định mỗi lần tải mới cần duyệt lại, chỉ miễn cho đúng bản vừa khôi phục. Ghi rõ cách xử lý quyền theo hash cũ trước khi thay đổi chính sách đang dùng.

**Nghiệm thu** — Giữ A, B, C. Chọn A và C thì B vẫn bị giữ. Thử sai máy, mã hết hạn, mã đã dùng, gửi đồng thời, yêu cầu rỗng và tải lại cùng nội dung. Đối chiếu Prompt, tệp trên đĩa, Dashboard và nhật ký.

### P0-04 · Sửa mất sự kiện tải xuống

**Sửa** trong [main.ts](backend/src/main.ts), [modules.ts](backend/src/modules.ts), [schema.prisma](backend/prisma/schema.prisma) và [DownloadMonitor.cs](windows-agent/Agent.Worker/DownloadMonitor.cs).

- [ ] Giữ `ValidationPipe` với `whitelist`. Thêm kiểm tra mảng `DownloadEventDto.events` và từng phần tử. Thử qua đúng pipeline NestJS vì gọi thẳng controller sẽ bỏ qua lỗi từng làm mất trường này.
- [ ] Ghi sự kiện cho cả tệp được cho phép và tệp bị giữ trong phạm vi giám sát. Tách quyết định ghi lịch sử khỏi `ShouldGate`. Lưu đúng kết quả, nguồn, độ tin cậy, thời điểm, dung lượng kể cả 0 byte và hash khi có.
- [ ] Lưu sự kiện chưa gửi trên đĩa, xử lý phản hồi theo từng mã hoặc theo lô nguyên tử. Chỉ xóa mục đã được backend xác nhận. Nếu máy chủ trả HTTP thành công nhưng nhận 0 sự kiện, Agent phải nhận biết và báo lỗi hoặc đối chiếu bản ghi đã có.
- [ ] Liên kết `DownloadEvent` với `FileAccessRequest` khi có yêu cầu. Giữ khả năng tra cứu yêu cầu cũ chưa có sự kiện tương ứng. Không tạo lịch sử giả hoặc cộng trùng.

**Nghiệm thu** — Gửi một sự kiện hợp lệ qua HTTP tới backend thử nghiệm, xác nhận trường `events` còn nguyên và DB tăng một dòng. Gửi lại cùng mã, tổng giữ nguyên. Kiểm thử lô sai định dạng, lô vượt giới hạn, sự kiện ngoại tuyến và trường hợp lưu xong nhưng mất phản hồi.

### P0-05 · Giới hạn quyền quản trị và bảo vệ kết nối LAN

**Hoàn thiện** trong [modules.ts](backend/src/modules.ts), [seed.ts](backend/prisma/seed.ts), [schema.prisma](backend/prisma/schema.prisma), [nginx.conf](frontend/nginx.conf), [docker-compose.yml](docker-compose.yml) và Agent.

- [ ] Kiểm tra quyền IT tại backend cho mọi API quản trị, cấp mã, thiết bị, điều khiển mạng, lịch sử, cấu hình và nhật ký. Chặn tài khoản nhân viên đăng nhập Dashboard và chặn cả token nhân viên còn hiệu lực. Tài khoản `ADMIN` hiện có được chuyển hoặc ánh xạ tương thích sang IT để tránh mất quyền quản trị.
- [ ] Cấp danh tính ổn định và thông tin xác thực riêng từng máy. IT có thể thu hồi hoặc cấp lại. Không dùng hostname hay một khóa chung trong MSI làm bằng chứng duy nhất. Agent chỉ gửi, truy vấn và nhận quyết định cho đúng máy của nó.
- [ ] Giữ quy trình nhận MSI từ IT. Thiết kế đăng ký ban đầu bằng mã dùng một lần hoặc IT xác nhận máy mới. Bảo vệ thông tin xác thực ở phía dịch vụ Windows, giới hạn quyền của Prompt. Không yêu cầu nhân viên nhập tài khoản quản trị IT.
- [ ] Dùng HTTPS nội bộ với chứng thư được tin cậy trên máy nhân viên. Kiểm tra kết nối tới đúng địa chỉ quản lý khi áp dụng tường lửa. Ghi rõ cách chuyển đổi Agent cũ, xác minh chính sách và hoàn tác nếu mất liên lạc.
- [ ] Kiểm tra quyền Windows của dịch vụ, cấu hình, kho cách ly và hàng đợi. Tài khoản nhân viên tiêu chuẩn không được sửa chính sách, tự duyệt, đọc tệp cách ly hay tự dừng/gỡ dịch vụ. IT vẫn có đường gỡ cài đặt và phục hồi hợp lệ.

**Nghiệm thu** — IT cũ vẫn đăng nhập được. Người chưa đăng nhập, nhân viên và Agent đều không dùng được API quản trị. Hai Agent thử nghiệm không thể xem hay thay đổi yêu cầu của nhau. Thu hồi một máy không ảnh hưởng máy còn lại.

## P1 · Quản lý máy, báo cáo và vận hành LAN

### P1-01 · Thiết bị và lịch sử trên Dashboard

**Hoàn thiện** trong [Worker.cs](windows-agent/Agent.Worker/Worker.cs), [modules.ts](backend/src/modules.ts), [App.vue](frontend/src/App.vue), [NetworkControls.vue](frontend/src/NetworkControls.vue) và [i18n.ts](frontend/src/i18n.ts).

- [ ] Dùng lại `employeeLabel`. Hiển thị tên nhân viên, tên máy, IP LAN, phiên bản Agent, lần kết nối gần nhất và tình trạng đồng bộ. Cảnh báo mất kết nối theo ngưỡng hiện có 90 giây. Tránh kết luận nhân viên đã gỡ Agent chỉ từ việc mất liên lạc.
- [ ] Đồng nhất nguồn dữ liệu giữa `GET /api/downloads` và `GET /api/downloads/statistics`. Bổ sung phân trang phía server thay cho giới hạn 500 dòng cố định. Lọc theo máy, nhân viên, khoảng thời gian, nguồn, loại tệp và trạng thái.
- [ ] Hiển thị rõ tệp cho phép, đang giữ, chờ gửi, đã duyệt, khôi phục thành công hoặc lỗi theo thông tin thực tế. Trạng thái chưa đồng bộ chỉ hiển thị cục bộ cho đến khi server nhận báo cáo.

**Nghiệm thu** — Dùng hơn 500 bản ghi thử, lọc và chuyển trang. Tổng thống kê khớp cùng bộ lọc, không mất yêu cầu lịch sử. Đổi tên máy hoặc IP vẫn giữ lịch sử đúng thiết bị.

### P1-02 · Phạm vi giám sát và nhận diện nguồn

**Hoàn thiện** trong [DownloadMonitor.cs](windows-agent/Agent.Worker/DownloadMonitor.cs).

- [ ] Hỗ trợ Downloads, Desktop, Documents và thư mục tùy chỉnh do IT cấu hình theo hồ sơ người dùng. Tránh quét toàn bộ ổ đĩa. Phân biệt tệp tải về với tài liệu nhân viên tự tạo, tệp tạm, bộ nhớ đệm và dữ liệu hoạt động của ứng dụng.
- [ ] Rà soát `_baseline` và `_seen`. Một đường dẫn cũ có thể chứa nội dung mới. Xử lý đổi tên, ghi đè, tải chậm, nhiều tệp đồng thời và sự kiện lặp của cùng một lần tải.
- [ ] Đối chiếu loại tệp thực tế khi có khả năng kiểm tra. Tệp thực thi đổi đuôi không được tự động miễn chỉ vì đuôi có trong danh sách. Không tự gán tên trình duyệt khi chỉ biết đường dẫn Downloads. Dùng `Unknown` và độ tin cậy thấp khi thiếu bằng chứng.

**Nghiệm thu** — Lập bảng kết quả cho Chrome, Edge, Cốc Cốc, Telegram và Zalo với tệp cho phép, tệp hạn chế, tệp đổi tên và vị trí lưu khác nhau. Chạy thêm ca tài liệu tự tạo và tệp tạm. Ghi rõ ứng dụng chưa có môi trường kiểm thử.

### P1-03 · Độ chính xác của lưu lượng mạng và gửi bù

**Hoàn thiện và kiểm chứng** trong [NetworkOutbox.cs](windows-agent/Agent.Worker/NetworkOutbox.cs), [AppTrafficMonitor.cs](windows-agent/Agent.Worker/AppTrafficMonitor.cs), [Worker.cs](windows-agent/Agent.Worker/Worker.cs), [modules.ts](backend/src/modules.ts) và [network-controls.ts](backend/src/network-controls.ts).

- [ ] Gán mã ổn định cho mẫu hoặc lô đã chốt. Gửi lại sau khi mất phản hồi không làm tăng tổng số byte hoặc tổng theo ứng dụng lần thứ hai. Lưu mẫu và cập nhật tổng theo ứng dụng nhất quán trong DB.
- [ ] Bảo toàn mẫu chưa xác nhận khi khởi động lại, ghi tệp lỗi hoặc API nhận một phần. Không xóa cả lô chỉ vì nhận HTTP thành công. Ghi nhận rõ trường hợp mẫu hết thời hạn lưu.
- [ ] Gửi bù đúng giờ, ngày và múi giờ báo cáo. Dữ liệu cũ không gây cảnh báo tăng tốc đột ngột. Phân biệt trường hợp bộ đo theo ứng dụng lỗi với không có ứng dụng phát sinh lưu lượng.

**Nghiệm thu** — Dùng mẫu có tổng byte biết trước, mô phỏng mất phản hồi sau khi ghi DB, qua nửa đêm, khởi động lại và kết nối lại. Tổng theo máy và từng ứng dụng không bị cộng trùng. Kiểm tra thực tế với một lần truyền tệp LAN có kiểm soát.

### P1-04 · Kiểm chứng chặn mạng, mở mạng và giới hạn tải lên

**Kiểm chứng** trong [NetworkGuard.cs](windows-agent/Agent.Worker/NetworkGuard.cs), [NetworkPolicy.ps1](windows-agent/Agent.Worker/NetworkPolicy.ps1), [network-controls.ts](backend/src/network-controls.ts) và [NetworkControls.vue](frontend/src/NetworkControls.vue).

- [ ] Chỉ tác động đến đúng máy được chọn. Miễn máy chủ IT, duy trì kênh quản lý LAN và cảnh báo IT trước khi thao tác có thể làm gián đoạn máy in hoặc thư mục chia sẻ.
- [ ] Phân biệt lệnh đã gửi, Agent xác nhận, lỗi và xác nhận hết hạn. Thử mức tải lên chung, mức riêng, miễn giới hạn, bỏ giới hạn và đo tốc độ thực tế.
- [ ] Kiểm tra cơ chế tự gỡ quy tắc mạng khi mất xác nhận và khi dừng dịch vụ. Giữ phương án khôi phục liên lạc cho IT. Chính sách giữ tệp ngoại tuyến phải hoạt động độc lập với cơ chế phục hồi mạng.

**Nghiệm thu** — Trên máy thử có quyền truy cập trực tiếp, IT chặn rồi mở lại được qua LAN. Xác nhận chỉ quy tắc của Agent bị thay đổi. Ghi lại tốc độ trước, trong và sau giới hạn, cùng trạng thái khi máy chủ IT tạm tắt.

### P1-05 · Cài mới và nâng cấp bằng MSI do IT cấp

**Hoàn thiện và kiểm chứng** theo [Package.wxs](windows-agent/installer/Package.wxs) và [hướng dẫn đóng gói](windows-agent/installer/README.md).

- [ ] Phân biệt cài lần đầu khi chưa có Agent và cập nhật khi Agent đang hoạt động. IT kiểm tra gói bằng chữ ký nhà phát hành hoặc SHA-256 đối chiếu từ nguồn IT tin cậy. Ngoại lệ cập nhật chỉ áp dụng đúng gói đã duyệt, không miễn toàn bộ đuôi `.msi`.
- [ ] Tạo gói có phiên bản mới trong thư mục đóng gói riêng. Giữ `UpgradeCode`, kiểm tra Worker và Prompt dùng được các thư viện sau khi đóng gói chung. Không ghi đè MSI cũ.
- [ ] Sau cài mới hoặc nâng cấp, Agent tự chạy, Prompt hoạt động trong phiên nhân viên và nhận đúng máy chủ LAN. Bảo toàn danh tính, tên nhân viên, chính sách, tệp đang giữ, yêu cầu và hàng đợi. Có hướng dẫn gỡ hoặc khôi phục do IT thực hiện.

**Nghiệm thu** — Cài mới, khởi động lại, nâng cấp từ 1.2.22 khi còn tệp chờ và mẫu mạng chưa gửi, mở khóa, gỡ bằng quyền IT và thử khôi phục. Không tạo thiết bị trùng hoặc để lại quy tắc mạng gây mất liên lạc.

## P2 · Giới hạn tốc độ tải xuống

### P2-01 · Xác định và thực thi giới hạn theo máy

**Hoàn thiện** sau khi xác định đường truyền cần giới hạn. Hiện có cảnh báo tải xuống và giới hạn tải lên. Chặn một tệp và giới hạn tốc độ nhận dữ liệu là hai yêu cầu riêng.

- [ ] Xác định lưu lượng cần giới hạn đi qua máy chủ, thiết bị mạng hay trực tiếp giữa hai máy LAN. Chọn nơi thực thi có thể kiểm soát đường truyền đó. Không mặc định mọi lưu lượng đều đi qua router.
- [ ] Với hạ tầng hỗ trợ, triển khai mức giới hạn theo máy, bỏ giới hạn, trạng thái thực thi và thử đo trước/sau. Khi hạ tầng chưa hỗ trợ, ghi rõ điều kiện còn thiếu và giữ nhãn **Chỉ cảnh báo** trên Dashboard.

**Nghiệm thu** — Đo trên đúng đường truyền LAN đã chọn, cả một và nhiều kết nối. Chỉ ghi đạt khi có số đo chứng minh giới hạn và khôi phục tốc độ sau khi bỏ giới hạn.

## Cách kiểm thử và bàn giao

Làm việc trong thư mục dự án hiện tại, giữ nguyên các thay đổi đang có. Dùng tệp mẫu vô hại, thư mục tạm, API giả lập và DB thử nghiệm riêng. Không đưa bí mật từ `.env`, cấu hình Agent hoặc dữ liệu nhân viên vào báo cáo. Nếu thay đổi Prisma, chuẩn bị cách nâng cấp và hoàn tác giữ dữ liệu. Không reset DB đang dùng.

Chạy từ thư mục gốc bằng PowerShell khi đã có các phụ thuộc tương ứng. Hai tệp kiểm thử Node hiện có chạy được với Node 22.18+ hoặc 24. Bài PowerShell dùng mô phỏng trong bộ nhớ. Máy đối chiếu chặn chạy trực tiếp tệp PowerShell, nên lệnh dưới đây dùng `RemoteSigned` riêng cho tiến trình kiểm thử khi IT cho phép. Không đổi chính sách toàn máy.

```powershell
node --test backend/test/lan.test.cjs backend/test/network-controls.test.cjs
powershell.exe -NoProfile -NonInteractive -ExecutionPolicy RemoteSigned -File .\windows-agent\installer\Test-NetworkPolicy.ps1
npm.cmd --prefix backend run prisma:generate
npm.cmd --prefix backend run build
npm.cmd --prefix frontend run build
dotnet build windows-agent/Agent.Worker/Agent.Worker.csproj -c Release -r win-x64
dotnet build windows-agent/Agent.Prompt/Agent.Prompt.csproj -c Release -r win-x64
```

Bổ sung kiểm thử tự động cho các lỗi đã sửa và ghi lệnh chạy thật vào nhật ký. Các lệnh trên chưa kiểm chứng việc cách ly, phân quyền, nâng cấp MSI hay tốc độ mạng thực tế. Chỉ thử thay đổi tường lửa, QoS, chính sách trình duyệt và cài/gỡ MSI trên máy thử của IT có đường phục hồi. Không tự triển khai lên máy nhân viên đang làm việc.

### Nhật ký thực hiện

Mỗi mục ghi một dòng. Sau khi hoàn thành, cập nhật các hướng dẫn vận hành bị ảnh hưởng. Báo cáo riêng các tiêu chí chưa đạt, chưa thử trên máy và các quyết định còn cần IT xác nhận.

| Mã | Trạng thái | Tệp đã sửa | Lệnh hoặc ca thử và kết quả | Hoàn tác hoặc việc còn lại |
|---|---|---|---|---|
| P0-01 | Đạt mô phỏng, chờ thử trên máy (MSI 2.0.1) | `Agent.Worker/QuarantineStore.cs` (ghi nguyên tử, `Update` khóa đọc-sửa-ghi, `Reconcile`), `Agent.Worker/FileRestore.cs` (mới: một luồng trả tệp, không ghi đè, kiểm kích thước + SHA-256, khác ổ thì chép tạm → kiểm → đổi tên), `Agent.Worker/DownloadMonitor.cs` (ghi danh sách trước khi chuyển tệp), `Agent.Worker/FileGateService.cs` (bỏ hàm trả tệp cũ xóa đích), `Agent.Worker.Tests/` (mới), `installer/Package.wxs` 2.0.1, `installer/README.md` | Ca tái hiện "tệp trùng tên" chạy trên mã cũ: thất bại đúng dự đoán (tệp tải trước bị ghi đè). Sau khi sửa: `dotnet test windows-agent/Agent.Worker.Tests/Agent.Worker.Tests.csproj` → 14/14 đạt (trùng tên, đích bị khóa, thiếu bản cách ly, không có quyền ghi, sai mã băm, khác ổ D:, 50 lần cập nhật đồng thời, thử lại sau lỗi, khôi phục sau gián đoạn khi giữ và khi trả, tệp mồ côi, hàng đợi hỏng). `node --test backend/test/lan.test.cjs backend/test/network-controls.test.cjs` → 8/8 đạt. `Test-NetworkPolicy.ps1` → PASS. MSI 2.0.1: ProductVersion 2.0.1, `msiexec /a` giải nén được, DLL và cấu hình trùng bản publish, kiểm tham chiếu 256 tệp chỉ thiếu 6 facade tùy chọn như các bản trước. | Hoàn tác: cài lại MSI 1.2.22 (cùng UpgradeCode; tệp đã chuyển vào Thùng rác ngày 23/12, khôi phục từ đó). Danh sách cũ trong `pending.json` vẫn đọc được vì chỉ thêm trường. Chưa thử: ổ đầy khi trả tệp, dừng dịch vụ thật giữa lúc trả (mới mô phỏng qua `Reconcile`). Popup chưa hiện trạng thái "đang trả / đã trả" (thuộc P0-03). |
