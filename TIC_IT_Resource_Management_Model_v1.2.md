# TIC IT Resource Management

## Tài liệu mô hình hệ thống -- Phiên bản 1.2

**Phiên bản:** 1.2 -- Thiết kế MVP\
**Mục tiêu:** Quản lý tập trung máy tính Windows của nhân viên; kiểm
soát ứng dụng được phép chạy; ghi nhận lịch sử tải xuống; hỗ trợ quy
trình yêu cầu và phê duyệt của IT Admin.\
**Phạm vi thử nghiệm:** 01 máy IT Admin, 01 máy nhân viên.\
**Hạ tầng dự kiến:** AWS EC2 -- Ubuntu -- Docker.\
**Công nghệ:** Vue 3, NestJS, PostgreSQL, Prisma, C# .NET Windows Agent,
WiX MSI.

------------------------------------------------------------------------

# 1. Tổng quan

TIC IT Resource Management là hệ thống quản trị thiết bị đầu cuối
(Endpoint Management) do doanh nghiệp tự phát triển. Hệ thống gồm một
máy chủ quản trị trung tâm và một Windows Agent cài trên từng máy tính
được công ty cho phép quản lý.

Hệ thống có hai chức năng nghiệp vụ trọng tâm:

1.  **Application Control:** Quản lý danh sách ứng dụng được phép cài
    đặt/chạy; nhân viên gửi yêu cầu, IT Admin xem xét và phê duyệt.
2.  **Download Control:** Ghi nhận metadata của các file được phát hiện
    tải xuống hoặc tạo mới từ các ứng dụng được giám sát; IT Admin tra
    cứu lịch sử tập trung.

Các module mở rộng gồm Device Management, Network Monitoring, USB
Control, Approval Workflow và Audit Logs.

## 1.1. Mục tiêu

-   Quản lý danh sách máy tính, người sử dụng và phòng ban.
-   Theo dõi trạng thái kết nối của Windows Agent.
-   Quản lý chính sách ứng dụng tập trung.
-   Ghi nhận tên file, đường dẫn, dung lượng, thời gian và mã SHA-256
    khi phát hiện file.
-   Nhận diện nguồn file ở mức độ tin cậy có thể xác minh.
-   Cho phép nhân viên gửi yêu cầu sử dụng phần mềm.
-   Cho phép IT Admin phê duyệt, từ chối hoặc thu hồi quyền.
-   Lưu lịch sử thao tác và thay đổi chính sách.
-   Có thể mở rộng từ 2 máy thử nghiệm lên quy mô dưới 100 máy.

## 1.2. Ngoài phạm vi MVP

MVP không mặc định thực hiện các chức năng sau:

-   Đọc nội dung tin nhắn Telegram, Zalo hoặc nội dung trao đổi cá nhân.
-   Tự động tải bản sao mọi file nhân viên về máy chủ.
-   Chặn mọi thao tác tải file từ mọi ứng dụng.
-   Giám sát toàn bộ lưu lượng mạng ở cấp router/firewall.
-   Điều khiển máy tính từ xa hoặc ghi màn hình.
-   Tự động áp dụng chính sách chặn nghiêm ngặt trên mọi phiên bản
    Windows chưa được kiểm thử.

------------------------------------------------------------------------

# 2. Kiến trúc tổng thể

``` mermaid
flowchart TB
    ADMIN[IT Admin]
    EMP[Nhân viên]
    subgraph AWS[AWS EC2 - Ubuntu]
      NGINX[Nginx / HTTPS]
      WEB[Vue 3 Dashboard]
      API[NestJS Backend]
      DB[(PostgreSQL)]
      POLICY[Policy & Approval Engine]
      AUDIT[Audit & Reporting]
      NGINX --> WEB
      NGINX --> API
      API --> DB
      API --> POLICY
      API --> AUDIT
    end
    subgraph PC1[Máy IT]
      A1[Windows Agent]
    end
    subgraph PC2[Máy nhân viên]
      A2[Windows Agent]
      AC[Windows Application Control]
      DM[Download Monitor]
      A2 --> AC
      A2 --> DM
    end
    ADMIN --> WEB
    EMP --> A2
    A1 <-->|HTTPS| API
    A2 <-->|HTTPS| API
```

## 2.1. Các thành phần

  -----------------------------------------------------------------------
  Thành phần              Công nghệ               Trách nhiệm
  ----------------------- ----------------------- -----------------------
  Dashboard               Vue 3 + TypeScript +    Giao diện IT Admin và
                          Element Plus            nhân viên

  Backend                 NestJS + TypeScript     API, xác thực, phân
                                                  quyền, nghiệp vụ

  ORM                     Prisma                  Truy cập Database

  Database                PostgreSQL              Lưu thiết bị, chính
                                                  sách, sự kiện, yêu cầu

  Windows Agent           C# .NET Worker Service  Thu thập dữ liệu, đồng
                                                  bộ chính sách

  Application Enforcement App Control for         Thực thi chính sách ứng
                          Business / AppLocker    dụng trên Windows

  Installer               WiX Toolset             Đóng gói Agent thành
                                                  MSI

  Reverse Proxy           Nginx                   HTTPS và định tuyến

  Deployment              Docker Compose          Chạy dịch vụ trên EC2
  -----------------------------------------------------------------------

## 2.2. Nguyên tắc kết nối

-   Windows Agent chủ động kết nối outbound đến máy chủ qua HTTPS.
-   Không yêu cầu mở cổng từ Internet vào máy nhân viên.
-   PostgreSQL chỉ được truy cập từ mạng nội bộ Docker hoặc máy chủ quản
    trị.
-   Không công khai cổng 5432.
-   Agent có danh tính và credential riêng theo từng thiết bị.
-   Mọi policy tải xuống phải được xác minh chữ ký và phiên bản trước
    khi áp dụng.

------------------------------------------------------------------------

# 3. Phân hệ Device Management

## 3.1. Chức năng

-   Đăng ký thiết bị lần đầu.
-   Quản lý hostname, mã thiết bị, người sử dụng, phòng ban.
-   Nhận diện Windows edition, version và build.
-   Ghi nhận địa chỉ IP gần nhất nếu được phép.
-   Heartbeat và trạng thái Online/Offline.
-   Theo dõi phiên bản Agent.
-   Thu hồi hoặc vô hiệu hóa thiết bị.

## 3.2. Trạng thái thiết bị

  Trạng thái    Ý nghĩa
  ------------- ------------------------------------------
  Pending       Đang chờ IT duyệt đăng ký
  Online        Agent vừa kết nối
  Offline       Quá thời gian heartbeat
  Disabled      Thiết bị bị vô hiệu hóa
  Quarantined   Thiết bị bị hạn chế theo quy trình xử lý

## 3.3. Chu kỳ hoạt động đề xuất

-   Heartbeat: mỗi 60 giây.
-   Đồng bộ policy: mỗi 5 phút hoặc khi có policy version mới.
-   Gửi sự kiện: theo lô, ví dụ mỗi 30--60 giây.
-   Khi offline: lưu hàng đợi cục bộ và gửi lại khi có kết nối.

------------------------------------------------------------------------

# 4. Phân hệ Application Control

## 4.1. Mục tiêu

Áp dụng mô hình **Default Deny / Allowlist**: chỉ các ứng dụng hoặc
thành phần đã được phê duyệt mới được phép chạy theo chính sách được
triển khai trên thiết bị.

Danh sách phần mềm cần quản lý ban đầu:

-   Telegram
-   AnyDesk
-   TeamViewer
-   Zalo
-   UltraViewer
-   Các ứng dụng khác
-   Phần mềm phục vụ công việc đã được IT phê duyệt

## 4.2. Quy trình yêu cầu và phê duyệt

``` mermaid
flowchart TD
    A[Nhân viên cần phần mềm] --> B[Gửi yêu cầu]
    B --> C[Backend lưu Pending]
    C --> D[IT Admin kiểm tra]
    D --> E{Quyết định}
    E -->|Từ chối| F[Lưu lý do và thông báo]
    E -->|Phê duyệt| G[Xác minh nhà phát hành, hash, phiên bản]
    G --> H[Tạo Allow Rule]
    H --> I[Tạo Policy Version]
    I --> J[Agent tải policy]
    J --> K[Agent kiểm tra chữ ký và tương thích]
    K --> L[Windows thực thi policy]
    L --> M[Agent gửi Policy ACK]
```

## 4.3. Các loại quy tắc

  Rule        Ý nghĩa
  ----------- ---------------------------------
  ALLOW       Cho phép ứng dụng chạy
  DENY        Chặn ứng dụng
  AUDIT       Chỉ ghi nhận, chưa chặn
  EXCEPTION   Ngoại lệ có phạm vi và thời hạn

## 4.4. Phương pháp nhận diện ứng dụng

Không chỉ dựa vào tên file. Nên ưu tiên:

1.  Chữ ký số và Publisher.
2.  Hash SHA-256.
3.  Product name, Original filename và metadata.
4.  Đường dẫn cài đặt như điều kiện bổ sung.
5.  Phiên bản và phạm vi thiết bị.

Hash thay đổi khi file được cập nhật; do đó cần quy trình cập nhật rule
và kiểm tra lại phiên bản.

## 4.5. Công nghệ thực thi

-   Ưu tiên Windows App Control for Business (trước đây gọi là WDAC)
    trên các phiên bản Windows được hỗ trợ.
-   Sử dụng AppLocker khi phù hợp với edition, build và yêu cầu quản
    trị.
-   Agent là thành phần quản lý, kiểm tra tương thích và đồng bộ;
    Windows là lớp thực thi chính sách.
-   Không tự viết cơ chế liên tục quét rồi tự ý đóng tiến trình thay cho
    cơ chế bảo mật của Windows.

## 4.6. Chế độ triển khai

  Chế độ     Mục đích
  ---------- -------------------------------
  Audit      Ghi nhận ứng dụng sẽ bị chặn
  Enforce    Thực thi chặn theo policy
  Rollback   Khôi phục policy tốt gần nhất

Không chuyển sang Enforce trước khi kiểm thử phần mềm nghiệp vụ, driver,
dịch vụ hệ thống và công cụ IT trên máy thử nghiệm.

------------------------------------------------------------------------

# 5. Phân hệ Download Control

## 5.1. Mục tiêu

Ghi nhận metadata của các file được phát hiện trên máy nhân viên, tập
trung vào các nguồn:

-   Telegram Desktop
-   Google Chrome
-   Microsoft Edge
-   Zalo
-   Ứng dụng khác / Unknown

Download Control trong MVP là chức năng **giám sát và lưu lịch sử**,
không mặc định chặn tải xuống hoặc tải nội dung file về máy chủ.

## 5.2. Dữ liệu ghi nhận

  Trường              Mô tả
  ------------------- ------------------------------------------------
  Device              Máy tính phát hiện file
  User                Tài khoản Windows liên quan, nếu xác định được
  Source App          Ứng dụng nguồn
  Source Confidence   Mức độ tin cậy của nhận diện
  File Name           Tên file
  File Path           Đường dẫn file, có kiểm soát quyền xem
  Extension           Phần mở rộng
  File Size           Dung lượng
  SHA-256             Mã băm file
  Detected At         Thời điểm phát hiện
  Detection Method    Phương pháp phát hiện
  Scan Status         Trạng thái quét nếu tích hợp

## 5.3. Phương pháp phát hiện

### Chrome và Edge

-   Theo dõi thư mục tải xuống được cấu hình.
-   Theo dõi sự kiện tạo/đổi tên file.
-   Kết hợp thông tin download history nếu được cấu hình và có quyền
    truy cập phù hợp.
-   Chờ file hoàn tất trước khi tính hash.
-   Không giả định mọi file mới trong Downloads đều là file tải từ trình
    duyệt.

### Telegram và Zalo

-   Theo dõi các thư mục lưu file đã được xác định qua kiểm thử.
-   Theo dõi sự kiện file được tạo và tiến trình liên quan.
-   Đối chiếu thời gian, đường dẫn, process và thông tin ứng dụng.
-   Nếu không đủ bằng chứng, ghi nguồn là Unknown hoặc source confidence
    thấp.
-   Không đọc tin nhắn hoặc nội dung hội thoại.

### Ứng dụng khác

-   Theo dõi các thư mục được IT cấu hình.
-   Có thể mở rộng bằng Windows Event Tracing for Windows (ETW) hoặc cơ
    chế giám sát file phù hợp.
-   Không tuyên bố phát hiện toàn bộ file trên toàn hệ thống nếu chưa
    triển khai và kiểm thử đầy đủ.

## 5.4. Quy trình phát hiện

``` mermaid
flowchart TD
    A[Phát hiện file mới hoặc thay đổi file] --> B[Đợi file hoàn tất ghi]
    B --> C[Thu thập tên, đường dẫn, dung lượng]
    C --> D[Đối chiếu process và nguồn]
    D --> E[Tính SHA-256]
    E --> F[Chống ghi nhận trùng]
    F --> G[Lưu hàng đợi cục bộ]
    G --> H[Gửi HTTPS theo lô]
    H --> I[Backend lưu PostgreSQL]
    I --> J[Dashboard hiển thị]
```

## 5.5. Giới hạn cần công khai

-   FileSystemWatcher chỉ phát hiện thay đổi file trong thư mục được
    giám sát; không tự xác định chắc chắn nguồn tải.
-   Một số ứng dụng lưu file vào thư mục riêng.
-   File có thể được đổi tên, di chuyển hoặc giải nén.
-   Tải file qua ứng dụng portable hoặc thư mục tùy chỉnh cần cơ chế
    giám sát bổ sung.
-   Download Control không thay thế antivirus, DLP hoặc Web Filtering.

------------------------------------------------------------------------

# 6. Thiết kế Database

Các bảng chính của hệ thống:

## 6.1. Nhóm quản trị

  Bảng            Mô tả
  --------------- -----------------
  users           Tài khoản
  roles           Vai trò
  departments     Phòng ban
  user_roles      Gán vai trò
  devices         Thiết bị
  device_agents   Danh tính Agent

## 6.2. Nhóm Application Control

  Bảng                           Mô tả
  ------------------------------ --------------------
  applications                   Danh mục ứng dụng
  application_versions           Phiên bản
  application_rules              Allow/Deny/Audit
  application_requests           Yêu cầu sử dụng
  application_approvals          Lịch sử duyệt
  application_installations      Phần mềm phát hiện
  application_execution_events   Sự kiện thực thi
  application_policy_versions    Phiên bản policy

## 6.3. Nhóm Download Control

  Bảng                       Mô tả
  -------------------------- -------------------
  download_sources           Danh mục nguồn
  download_events            Lịch sử file
  download_file_metadata     Metadata chi tiết
  download_scan_results      Kết quả quét
  download_monitor_configs   Cấu hình giám sát
  download_event_batches     Lô dữ liệu Agent

## 6.4. Nhóm hệ thống

  Bảng                 Mô tả
  -------------------- --------------------------------
  policies             Chính sách tổng thể
  policy_assignments   Gán policy cho thiết bị
  agent_commands       Tác vụ đã định nghĩa gửi Agent
  audit_logs           Nhật ký quản trị
  notifications        Thông báo

## 6.5. Nguyên tắc dữ liệu

-   Sử dụng UUID làm khóa chính.
-   Lưu thời gian theo UTC (`TIMESTAMPTZ`).
-   Index theo `device_id`, `detected_at`, `source_app`, `sha256`.
-   Dữ liệu Agent gửi lên phải có idempotency key hoặc batch ID để chống
    trùng.
-   Không cho Agent tự sửa hoặc xóa audit log trên máy chủ.
-   Thiết lập thời hạn lưu trữ và quy trình xóa dữ liệu.
-   Giới hạn quyền xem file path và thông tin nhân viên.

------------------------------------------------------------------------

# 7. Backend NestJS API

## 7.1. Cấu trúc module

``` text
backend/src/modules/
├── auth/
├── users/
├── roles/
├── departments/
├── devices/
├── agents/
├── policies/
├── application-control/
│   ├── applications/
│   ├── rules/
│   ├── requests/
│   ├── approvals/
│   └── policy-builder/
├── download-control/
│   ├── downloads/
│   ├── sources/
│   ├── monitoring/
│   ├── scanning/
│   └── reporting/
├── audit/
├── notifications/
└── dashboard/
```

## 7.2. API Agent

  Method   Endpoint                             Chức năng
  -------- ------------------------------------ ------------------------
  POST     `/api/agent/register`                Đăng ký Agent
  POST     `/api/agent/heartbeat`               Heartbeat
  GET      `/api/agent/policies`                Lấy policy
  POST     `/api/agent/policy-ack`              Xác nhận policy
  POST     `/api/agent/download-events/batch`   Gửi download events
  POST     `/api/agent/application-events`      Gửi application events
  POST     `/api/agent/software-inventory`      Gửi danh mục phần mềm

## 7.3. API Dashboard

  Method   Endpoint                                  Chức năng
  -------- ----------------------------------------- -------------------
  GET      `/api/devices`                            Danh sách máy
  GET      `/api/downloads`                          Lịch sử file
  GET      `/api/downloads/:id`                      Chi tiết file
  GET      `/api/downloads/statistics`               Thống kê
  GET      `/api/applications`                       Danh mục ứng dụng
  GET      `/api/application-rules`                  Quy tắc
  POST     `/api/application-requests`               Gửi yêu cầu
  POST     `/api/application-requests/:id/approve`   Phê duyệt
  POST     `/api/application-requests/:id/reject`    Từ chối
  POST     `/api/application-rules`                  Tạo rule
  GET      `/api/audit-logs`                         Nhật ký

## 7.4. Quy tắc API

-   Dùng JWT cho người dùng Dashboard.
-   Dùng credential riêng cho từng Agent.
-   Có cơ chế xoay vòng/revoke credential.
-   Validate dữ liệu đầu vào bằng DTO.
-   Phân quyền RBAC.
-   Rate limit API Agent.
-   Giới hạn kích thước batch.
-   Không nhận lệnh shell tùy ý từ Dashboard.
-   Phê duyệt và tạo policy phải nằm trong transaction phù hợp.
-   Mọi thao tác thay đổi policy phải ghi Audit Logs.

------------------------------------------------------------------------

# 8. Dashboard Vue 3

## 8.1. Menu chính

``` text
TIC IT RESOURCE MANAGEMENT
│
├── Dashboard
│
├── Device Management
│   ├── All Devices
│   ├── Device Details
│   └── Agent Status
│
├── Application Control
│   ├── Application Inventory
│   ├── Allowed Applications
│   ├── Blocked Applications
│   ├── Approval Requests
│   └── Policy Management
│
├── Download Control
│   ├── Download Overview
│   ├── Download History
│   ├── Source Statistics
│   └── File Details
│
├── Network Monitoring
│
├── USB Control
│
├── Audit Logs
│
└── System Settings
```

## 8.2. Dashboard tổng quan

Các chỉ số:

-   Tổng số thiết bị.
-   Thiết bị Online/Offline.
-   Agent lỗi hoặc chưa đồng bộ policy.
-   Số yêu cầu chờ duyệt.
-   Tổng file được phát hiện.
-   Tổng dung lượng file.
-   Số file theo nguồn Telegram, Chrome, Edge, Zalo và Unknown.
-   Số ứng dụng được phép/chặn.
-   Sự kiện cần IT kiểm tra.

## 8.3. Download History

Bộ lọc:

-   Từ ngày -- đến ngày.
-   Nhân viên.
-   Phòng ban.
-   Thiết bị.
-   Nguồn ứng dụng.
-   Phần mở rộng.
-   Dung lượng.
-   SHA-256.
-   Detection confidence.

Bảng kết quả:

  -----------------------------------------------------------------------------------------------
  Thời gian      Nhân viên      File           Nguồn                               Dung lượng
  -------------- -------------- -------------- ----------------------------------- --------------
  Thời điểm phát Người dùng     Tên file       Telegram/Chrome/Edge/Zalo/Unknown   MB/GB
  hiện                                                                             

  -----------------------------------------------------------------------------------------------

## 8.4. Application Approval Center

Hiển thị:

-   Người yêu cầu.
-   Thiết bị.
-   Tên ứng dụng.
-   Publisher.
-   Version.
-   Hash.
-   Lý do.
-   Phạm vi xin quyền.
-   Thời hạn xin quyền.
-   Người xử lý.
-   Kết quả triển khai policy.

------------------------------------------------------------------------

# 9. Windows Agent và MSI Installer

## 9.1. Cấu trúc source

``` text
windows-agent/
├── TIC.Agent.Service/
│   ├── Program.cs
│   ├── AgentWorker.cs
│   ├── ApiClient.cs
│   ├── DeviceRegistration.cs
│   ├── HeartbeatService.cs
│   ├── PolicyService.cs
│   ├── ApplicationControl/
│   │   ├── ApplicationScanner.cs
│   │   ├── PolicyVerifier.cs
│   │   ├── WdacAdapter.cs
│   │   ├── AppLockerAdapter.cs
│   │   └── PolicyRollback.cs
│   ├── DownloadControl/
│   │   ├── DownloadMonitor.cs
│   │   ├── BrowserMonitor.cs
│   │   ├── TelegramMonitor.cs
│   │   ├── ZaloMonitor.cs
│   │   ├── FileCompletionDetector.cs
│   │   └── FileHashService.cs
│   ├── Storage/
│   │   ├── LocalEventQueue.cs
│   │   └── EventDeduplicator.cs
│   └── Security/
│       ├── DeviceIdentity.cs
│       └── CertificateValidator.cs
│
└── TIC.Agent.Installer/
    └── Product.wxs
```

## 9.2. Nhiệm vụ Agent

-   Cài dưới dạng Windows Service.
-   Tự khởi động cùng Windows.
-   Đăng ký thiết bị.
-   Gửi heartbeat.
-   Đồng bộ policy.
-   Thu thập download events.
-   Quét danh mục phần mềm.
-   Lưu queue khi mất kết nối.
-   Gửi dữ liệu theo batch.
-   Xác minh policy trước khi áp dụng.
-   Gửi trạng thái thực thi về Backend.

## 9.3. MSI Installer

Tên bộ cài dự kiến:

`TIC_IT_Resource_Agent_Setup_v1.2.msi`

Bộ cài cần:

-   Cài Windows Service.
-   Tạo thư mục dữ liệu với ACL phù hợp.
-   Cấu hình server URL.
-   Nhận enrollment token riêng cho thiết bị.
-   Kiểm tra phiên bản Windows.
-   Có quy trình nâng cấp.
-   Có quy trình gỡ cài đặt được IT quản lý.
-   Ký số MSI bằng chứng thư Code Signing khi phát hành.

MSI chưa được coi là hoàn chỉnh cho tới khi kiểm thử cài mới, nâng cấp,
gỡ cài đặt, mất kết nối và phục hồi trên từng nhóm Windows mục tiêu.

------------------------------------------------------------------------

# 10. Phân quyền người dùng

  Chức năng                         Employee   IT Admin        IT Manager   Super Admin
  ------------------------- ---------------- ---------- ----------------- -------------
  Xem thiết bị của mình                   Có         Có                Có            Có
  Xem tất cả thiết bị                  Không         Có                Có            Có
  Xem lịch sử download        Không mặc định         Có        Theo quyền            Có
  Gửi yêu cầu phần mềm                    Có         Có                Có            Có
  Phê duyệt yêu cầu                    Không         Có   Theo thẩm quyền            Có
  Tạo application rule                 Không         Có        Theo quyền            Có
  Thay đổi cấu hình Agent              Không    Hạn chế    Không mặc định            Có
  Xem Audit Logs                       Không         Có        Theo quyền            Có
  Quản lý tài khoản                    Không    Hạn chế    Không mặc định            Có

------------------------------------------------------------------------

# 11. Hạ tầng AWS và Docker

## 11.1. Cấu hình thử nghiệm

  Thành phần                      Đề xuất
  ------------------------------- -----------------------------
  Cloud                           AWS EC2
  Region                          Singapore -- ap-southeast-1
  OS                              Ubuntu 24.04 LTS
  Instance thử nghiệm tiết kiệm   t3.micro
  RAM                             1 GB
  Storage                         20 GB gp3
  Reverse Proxy                   Nginx
  Backend                         NestJS
  Database                        PostgreSQL
  Frontend                        Vue build static
  SSL                             Let's Encrypt

Lưu ý: t3.micro 1 GB RAM chỉ phù hợp thử nghiệm tối giản. Nên build ứng
dụng ngoài EC2 và triển khai image đã build; không chạy thêm dịch vụ
nặng. Nếu thường xuyên thiếu RAM hoặc swap, cần nâng cấp cấu hình.

## 11.2. Docker Compose dự kiến

``` yaml
services:
  postgres:
    image: postgres:16-alpine
    restart: unless-stopped
    environment:
      POSTGRES_DB: tic_it_resource
      POSTGRES_USER: tic_admin
      POSTGRES_PASSWORD: ${DB_PASSWORD}
    volumes:
      - postgres_data:/var/lib/postgresql/data
    networks:
      - internal

  backend:
    image: tic-it-backend:1.2
    restart: unless-stopped
    environment:
      DATABASE_URL: ${DATABASE_URL}
      JWT_SECRET: ${JWT_SECRET}
    depends_on:
      - postgres
    networks:
      - internal

  frontend:
    image: tic-it-frontend:1.2
    restart: unless-stopped
    networks:
      - internal

  nginx:
    image: nginx:alpine
    restart: unless-stopped
    ports:
      - "80:80"
      - "443:443"
    networks:
      - internal

volumes:
  postgres_data:

networks:
  internal:
    driver: bridge
```

Các giá trị bí mật phải đặt trong `.env` hoặc secret manager, không
commit vào Git. Database không publish cổng ra Internet. Cần bổ sung cấu
hình Nginx, TLS, healthcheck, backup và giới hạn tài nguyên trước
production.

------------------------------------------------------------------------

# 12. Kế hoạch triển khai MVP

## Giai đoạn 1 -- Core System

-   Tạo EC2.
-   Cài Docker.
-   Triển khai PostgreSQL.
-   Triển khai NestJS.
-   Triển khai Vue Dashboard.
-   Đăng nhập và phân quyền.

## Giai đoạn 2 -- Device Management

-   Build Agent.
-   Đăng ký thiết bị.
-   Heartbeat.
-   Hiển thị Online/Offline.
-   Đồng bộ policy.

## Giai đoạn 3 -- Download Control

-   Theo dõi thư mục tải xuống.
-   Nhận diện file hoàn tất.
-   Tính SHA-256.
-   Phát hiện nguồn Chrome/Edge.
-   Kiểm thử Telegram/Zalo.
-   Gửi sự kiện về AWS.
-   Hiển thị lịch sử.

## Giai đoạn 4 -- Application Control

-   Quét phần mềm.
-   Xây dựng Allowlist.
-   Tích hợp App Control.
-   Chạy Audit Mode.
-   Kiểm tra tương thích.
-   Chuyển Enforce có kiểm soát.

## Giai đoạn 5 -- Approval Workflow

-   Nhân viên gửi yêu cầu.
-   IT Admin phê duyệt.
-   Tạo policy version.
-   Agent đồng bộ.
-   Xác nhận kết quả.
-   Lưu Audit Logs.

## Giai đoạn 6 -- MSI và thử nghiệm

-   Build MSI.
-   Ký số.
-   Cài trên máy nhân viên.
-   Kiểm tra cài đặt/nâng cấp/gỡ.
-   Kiểm tra offline/online.
-   Kiểm tra rollback.
-   Đánh giá trước khi mở rộng.

------------------------------------------------------------------------

# 13. Kịch bản nghiệm thu 2 máy

    STT Kịch bản                         Kết quả mong đợi
  ----- -------------------------------- ----------------------------------------------
      1 Cài Agent máy nhân viên          Thiết bị đăng ký thành công
      2 Máy nhân viên mất Internet       Agent lưu queue
      3 Máy kết nối lại                  Queue được gửi lên
      4 Tải file Chrome                  Có sự kiện file
      5 Tải file Edge                    Có sự kiện file
      6 Tải file Telegram                Ghi nhận nếu thư mục và nguồn được nhận diện
      7 Tải file Zalo                    Ghi nhận theo kết quả kiểm thử
      8 File được đổi tên                Không tạo bản ghi trùng không cần thiết
      9 Nhân viên gửi yêu cầu ứng dụng   Backend lưu Pending
     10 IT phê duyệt                     Tạo policy version
     11 Agent nhận policy                Có ACK
     12 Ứng dụng chưa được duyệt         Bị chặn khi Enforce đã được xác nhận
     13 Policy lỗi                       Có cảnh báo và phương án rollback
     14 IT xem lịch sử                   Đúng thiết bị, thời gian và quyền

------------------------------------------------------------------------

# 14. Bảo mật, quyền riêng tư và vận hành

-   Thông báo rõ cho nhân viên về phạm vi giám sát thiết bị công ty.
-   Chỉ thu thập metadata cần thiết; không đọc nội dung tin nhắn.
-   Không tự động tải file nhân viên về máy chủ.
-   Mã hóa kết nối bằng HTTPS.
-   Mỗi Agent có credential riêng.
-   Policy có chữ ký và version.
-   Không cho Dashboard gửi lệnh shell tùy ý.
-   Audit Logs phải được bảo vệ khỏi sửa/xóa trái phép.
-   Phân quyền xem dữ liệu theo vai trò.
-   Thiết lập thời hạn lưu trữ, ví dụ 90 ngày, và quy trình xóa.
-   Có backup PostgreSQL và kiểm tra khôi phục.
-   Có quy trình xử lý sự cố và thu hồi thiết bị.

------------------------------------------------------------------------

# 15. Tiêu chí hoàn thành phiên bản 1.2

MVP được xem là đạt yêu cầu khi:

1.  IT Admin đăng nhập Dashboard được.
2.  Nhân viên cài Agent bằng MSI.
3.  Thiết bị đăng ký và hiển thị Online/Offline.
4.  Agent gửi heartbeat về AWS.
5.  Download Monitor ghi nhận file theo các nguồn đã cấu hình và thể
    hiện độ tin cậy nhận diện.
6.  Dashboard lọc được lịch sử theo máy, nhân viên, thời gian, nguồn và
    loại file.
7.  Nhân viên gửi được yêu cầu phần mềm.
8.  IT Admin phê duyệt và tạo được policy version.
9.  Agent xác nhận kết quả đồng bộ.
10. Application Control thực thi được policy trên máy Windows đã kiểm
    thử.
11. Có Audit Logs và cơ chế rollback.
12. Hệ thống không làm gián đoạn phần mềm nghiệp vụ đã được xác định là
    hợp lệ.

## Kết luận

TIC IT Resource Management 1.2 được định hướng là một hệ thống quản lý
máy tính nhân viên tập trung, trong đó:

-   **Device Management:** Biết máy nào đang hoạt động.
-   **Application Control:** Biết ứng dụng nào được phép chạy.
-   **Download Control:** Biết file nào được phát hiện tải xuống, từ ứng
    dụng nào ở mức độ có thể xác minh.
-   **Approval Workflow:** Nhân viên gửi yêu cầu, IT Admin phê duyệt.
-   **Audit Logs:** Có lịch sử để kiểm tra và truy vết.

Lộ trình ưu tiên là hoàn thiện Core Backend + Database + Dashboard, sau
đó xây dựng Windows Agent và MSI, cuối cùng mới bật chính sách
Application Control ở chế độ Enforce sau khi kiểm thử an toàn trên 2
máy.
