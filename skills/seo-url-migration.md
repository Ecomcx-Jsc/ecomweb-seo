---
name: seo-url-migration
description: "Đổi đường dẫn, đổi tên miền, chuyển website hay đổi nền tảng mà không mất lượt tìm kiếm: bảng ánh xạ và chuyển hướng."
---
# Đổi đường dẫn và chuyển website

**[Google]** tài liệu Google; **[Plugin]** Ecomcx SEO; **[Kinh nghiệm]** thông lệ.

## Trước khi đổi
- [Google] Chỉ đổi một thứ mỗi lần (tên miền, rồi mới giao diện…), chọn lúc ít khách; site lớn thử một phần trước.
- [Google] Lập bảng URL cũ → URL mới. Lấy URL cũ từ sitemap, thống kê truy cập, log, Search Console; gồm cả ảnh, tệp tải.
- [Google] Xác minh cả địa chỉ cũ và mới trong Search Console; kiểm robots.txt và `noindex` dùng lúc dựng thử.
- [Google] Trang gộp hoặc xoá không có chỗ thay: trả 404/410.

## Khi đổi
- [Google] Chuyển hướng phía máy chủ 301/308, từng trang tới trang tương ứng, trỏ thẳng đích cuối; không dồn về trang chủ.
- [Google] Trang mới có canonical tự trỏ; cập nhật hreflang, sitemap, liên kết nội bộ sang URL mới.
- [Google] Đổi tên miền hoặc tên miền phụ: gửi "Change of Address" trong Search Console (không cần khi chỉ chuyển HTTPS, www, hay đổi đường dẫn).

## Sau khi đổi
- [Google] Thứ hạng dao động tạm thời; site vừa và nhỏ thường mất vài tuần hoặc hơn.
- [Google] Giữ chuyển hướng ít nhất 1 năm; 301 không làm mất PageRank. Cập nhật liên kết ở mạng xã hội, quảng cáo, trang dẫn tới.
- [Kinh nghiệm] Theo dõi SEO › 404 hằng ngày trong vài tuần đầu.

## Trong plugin
- [Plugin] Đổi đường dẫn bài đã đăng thì tự tạo chuyển hướng; SEO › Chuyển hướng nhập/xuất CSV, khớp theo mẫu, chặn vòng lặp và kiểm tra đường dẫn.
- Đừng đổi đường dẫn bài đang có khách chỉ để thêm từ khoá: lợi ít, rủi ro nhiều.

## Nguồn (đọc ngày 2026-12-25)
- https://developers.google.com/search/docs/crawling-indexing/site-move-with-url-changes
- https://developers.google.com/search/docs/crawling-indexing/301-redirects
- https://developers.google.com/search/docs/crawling-indexing/url-structure
