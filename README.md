# Ecomcx SEO

Plugin tối ưu tìm kiếm cho Ecomweb — một gói duy nhất, đủ tính năng.

## Bản 1.6.0

- Chặn vòng chuyển hướng và đích ngoài HTTP(S), kiểm tra cả quy tắc nhập và giữ query trước fragment. Nếu tham số trùng, ưu tiên giá trị đã khai báo ở đích.
- Trang quản trị hiển thị mã HTTP thực tế. Core có hỗ trợ trạng thái mới trả đúng 301, 302, 307, 308, 410 hoặc 451. Core cũ trả 308 cho 301, 307 cho 302 và 404 cho 410/451.
- Cài đặt đã lưu giữ đúng trạng thái noindex, phân loại sitemap và lựa chọn schema theo bài. Công tắc Analytics điều khiển thẻ GA4/GTM theo consent. Search Console vẫn dùng kết nối riêng.
- Kiểm tra từ khoá theo quyền đọc. Phân tích website giới hạn ở cùng origin. Tạo chuyển hướng từ lỗi 404 cần cả hai quyền và chỉ xoá các dòng đã chuyển.
- Cài đặt và sửa hàng loạt dùng mốc phiên bản để phát hiện xung đột. Các trang Chuyển hướng, 404, Phân tích và Sửa hàng loạt giữ menu và thanh trên khi dùng khổ rộng hoặc khung mặc định của core cũ.

## Tính năng

- **Tiêu đề & Meta**: mẫu tiêu đề/mô tả theo từng loại trang (bài, trang, loại nội dung riêng, chuyên mục, thẻ, tác giả, lưu trữ ngày, tìm kiếm, 404, trang chủ) với biến `%title%`, `%sep%`, `%sitename%`, `%excerpt%`, `%category%`, `%currentyear%`…; robots nâng cao; canonical; tự noindex trang rỗng, phân trang, tìm kiếm, bài có mật khẩu.
- **Hộp SEO khi soạn bài**: xem trước kết quả Google (máy tính/điện thoại), từ khoá chính + từ khoá phụ, điểm 0–100 cập nhật khi gõ (~30 tiêu chí), cảnh báo từ khoá đã dùng ở bài khác, chuyên mục chính, nội dung trụ cột, Open Graph / X (Twitter), schema riêng.
- **Schema JSON-LD**: Organization/Person, WebSite + tìm kiếm, WebPage, Article, BreadcrumbList, ảnh chính; 15 loại schema thêm cho từng bài (FAQ, HowTo, Product, Service, Event, Recipe, Course, JobPosting, SoftwareApplication, Book, VideoObject, LocalBusiness, Person, tuỳ chỉnh); mẫu schema tự áp theo loại nội dung/chuyên mục.
- **Sitemap**: chọn loại nội dung, loại trừ ID, ảnh, bỏ trang noindex/canonical nơi khác; `news-sitemap.xml` (Google News), `video-sitemap.xml`; sitemap HTML.
- **Chuyển hướng**: 301/302/307/308/410/451; khớp chính xác, chứa, bắt đầu, kết thúc, biểu thức chính quy (`$1`); nhiều nguồn một đích; tự tạo khi đổi đường dẫn bài đã đăng; nhập/xuất CSV; kiểm tra đường dẫn.
- **Theo dõi 404**: ghi URL, lượt, trang dẫn tới (chế độ nâng cao: trình duyệt, IP); bỏ qua theo mẫu; tạo chuyển hướng từ danh sách.
- **Breadcrumbs**, **SEO hình ảnh** (alt/title tự động), liên kết ngoài nofollow/tab mới, **robots.txt**, **llms.txt**.
- **Xác minh website** (Google, Bing, Yandex, Baidu, Pinterest, Norton), **Google Analytics 4 / Tag Manager**, **Google Search Console** (lượt nhấp, hiển thị, vị trí, theo dõi từ khoá).
- **Local SEO**: địa chỉ, toạ độ, giờ mở cửa → schema + shortcode.
- **IndexNow**: báo Bing, Yandex… khi đăng/sửa/xoá bài; gửi tay; lịch sử.
- **Phân tích website** và phân tích một trang bất kỳ; **sửa SEO hàng loạt**; cột SEO trong danh sách bài; widget bảng tin.
- **Công cụ**: sao lưu/nhập cài đặt, khôi phục mặc định, chuyển dữ liệu từ plugin SEO Toolkit và plugin Chuyển hướng.

Mỗi nhóm là một module bật/tắt ở **SEO › Bảng điều khiển**; module tắt không chạy.

## Shortcode

| Shortcode | Hiển thị |
|---|---|
| `[ecx_breadcrumbs]` | Breadcrumbs (khớp BreadcrumbList trong JSON-LD) |
| `[ecx_toc levels="2,3" title="Mục lục"]` | Mục lục theo tiêu đề trong bài |
| `[ecx_faq]` | Câu hỏi của schema FAQ trong bài |
| `[ecx_contact_info show="name,address,phone,email,hours,map"]` | Thông tin liên hệ từ Local SEO |
| `[ecx_html_sitemap types="page,post" limit="200"]` | Trang liệt kê nội dung cho người đọc |

## Phân quyền

| Capability | Mặc định | Cho phép |
|---|---|---|
| `ecx_seo_edit` | Quản trị viên, Biên tập viên, Tác giả | Hộp SEO, sửa hàng loạt, bảng điều khiển |
| `ecx_seo_redirects` | Quản trị viên, Biên tập viên | Chuyển hướng |
| `ecx_seo_404` | Quản trị viên, Biên tập viên | Theo dõi 404 |
| `ecx_seo_analysis` | Quản trị viên, Biên tập viên | Phân tích, Search Console |
| `ecx_seo_settings` | Quản trị viên | Cài đặt, schema, sitemap, công cụ |

## Dữ liệu

- Cài đặt: option `ecx_seo` (khoá tài khoản dịch vụ Google chỉ lưu ở máy chủ, không trả về trình duyệt).
- SEO của bài/chuyên mục: meta `_ecx_seo` (không ra API công khai; phần cần cho website nằm ở `extra.ecxSeo`).
- Bảng: `ecx_seo_redirects`, `ecx_seo_404`, `ecx_seo_indexnow` (xoá khi gỡ plugin).

## Cài đặt

Tải gói `ecomcx-seo-<phiên bản>.zip` lên ở **Plugin › Tải plugin lên**, rồi bật. Gỡ ở cùng trang (chọn giữ hoặc xoá dữ liệu).

## Phát triển

Repo này là mã nguồn gốc. Ecomweb đi kèm một bản sao ở `plugins/ecomcx-seo` (đồng bộ từ đây khi phát hành); backend tham chiếu gói NuGet `Ecomweb.Plugin.Sdk` (feed `sdk/nuget` của Ecomweb, hoặc đặt `CMS_NUGET_FEED`):

```bash
npm run typecheck && npm test
dotnet build backend
dotnet test test/backend -p:RestoreConfigFile="$PWD/backend/nuget.config"
npx github:Ecomcx-Jsc/ecomweb-sdk validate .   # manifest + locales (cú pháp ICU, khoá/biến khớp giữa vi và en)
npx github:Ecomcx-Jsc/ecomweb-sdk pack .       # build backend + admin → dist/ecomcx-seo-<phiên bản>.zip
# Trong repo Ecomweb (sau khi đồng bộ bản sao):
python3 tests/plugins/ecomcx_seo_test.py      # kiểm thử API + website
node tests/e2e/ecomcx-seo-ui.mjs              # kiểm thử giao diện admin (vi/en)
```

Cấu trúc: `backend/` (C#, .NET 10), `admin/src/` (React, trang quản trị + hộp SEO), `frontend/` (React Server Components cho website: meta, JSON-LD, shortcode, route), `plugin.json` (khai báo), `locales/{vi,en}.json` (bản dịch theo khoá, ICU MessageFormat — admin dùng `t()` từ `admin/src/i18n.ts`, backend dùng `Text.T("ecomcx-seo:khoá")`).

Đặt `SEO_TEST_POSTGRES` tới PostgreSQL thử nghiệm để chạy thêm các ca API với dữ liệu thật. Mỗi ca tạo và dọn schema riêng.
