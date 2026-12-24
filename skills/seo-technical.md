---
name: seo-technical
description: "Kiểm tra kỹ thuật SEO: vì sao trang không lên Google, noindex, robots.txt, canonical, sitemap, chuyển hướng, lỗi 404, tốc độ và Core Web Vitals."
---
# Kiểm tra kỹ thuật

**[Google]** tài liệu Google; **[Plugin]** Ecomcx SEO làm gì; **[Kinh nghiệm]** thông lệ.

## Trang không lên Google: kiểm theo thứ tự
1. Trang trả 200, không cần đăng nhập, không bị chặn.
2. Không có `noindex` (thẻ meta hoặc header X-Robots-Tag).
3. robots.txt không chặn.
4. Canonical trỏ đúng chính nó (hoặc trang bạn muốn hiện).
5. Có liên kết tới từ trang khác, có trong sitemap.
6. Kiểm bằng công cụ URL Inspection của Search Console.
- [Google] Làm đúng hết vẫn không bảo đảm được thu thập, lập chỉ mục hay hiển thị. Không ai trả tiền để lên hạng được.

## Index và robots.txt
- [Google] Muốn ẩn khỏi kết quả: dùng `noindex` hoặc đặt mật khẩu. robots.txt chỉ quản việc thu thập; trang bị chặn vẫn có thể hiện URL.
- [Google] Để `noindex` có tác dụng, trang KHÔNG được bị robots.txt chặn. `noindex` viết trong robots.txt không được hỗ trợ.
- [Plugin] Bài, trang có ô "không cho công cụ tìm kiếm hiển thị"; bài có mật khẩu, trang tìm kiếm, trang 404 tự noindex theo cài đặt.

## Canonical
- [Google] Tín hiệu mạnh: chuyển hướng và `rel="canonical"`; sitemap là tín hiệu yếu. Không bắt buộc khai nhưng nên có canonical tự trỏ.
- [Google] Dùng URL tuyệt đối, liên kết nội bộ trỏ thẳng URL canonical, không chỉ định hai URL khác nhau ở hai nơi,
  không dùng robots.txt hay noindex để chọn canonical.
- [Plugin] Tự đặt canonical; chỉ điền ô canonical riêng khi bài cố ý trùng trang khác.

## Sitemap
- [Google] Giúp tìm trang, không bảo đảm lập chỉ mục. Site khoảng 500 trang trở xuống, liên kết đầy đủ thì có thể không cần.
  Mỗi tệp tối đa 50.000 URL hoặc 50 MB. Google bỏ qua `priority` và `changefreq`; `lastmod` chỉ được dùng khi trung thực.
- [Plugin] Tạo sitemap tự động; trang noindex hoặc canonical đi nơi khác được bỏ ra theo cài đặt.

## Chuyển hướng
- [Google] Đổi địa chỉ lâu dài: 301 hoặc 308 (đích thành canonical). Tạm thời: 302, 307 (URL cũ được giữ trong kết quả).
- [Google] Trỏ thẳng đích cuối; tránh chuỗi (Googlebot theo tối đa 10 bước, nên không quá 3).
- [Google] Đừng dồn nhiều URL cũ về trang chủ hay trang không liên quan — có thể bị coi là lỗi 404 mềm.

## 404 và lỗi máy chủ
- [Google] 404/410 (và mọi 4xx trừ 429) làm URL bị loại khỏi chỉ mục. Trang báo "không tìm thấy" mà trả 200 là soft 404.
  5xx và 429 làm Google giảm tốc độ thu thập; lỗi kéo dài thì URL bị loại.
- [Google] Trang đã xoá và không có trang thay thế: cứ để 404/410. Không chuyển tất cả 404 về trang chủ, không chặn chúng bằng robots.txt.
- [Kinh nghiệm] Chỉ chuyển hướng 404 nhiều lượt có trang thay thế thật sự tương ứng. Đường dẫn do bot dò (.php, .env) thì bỏ qua.
- [Plugin] SEO › 404 ghi lại đường dẫn lỗi, số lượt, trang dẫn tới; tạo chuyển hướng ngay từ danh sách.

## Tốc độ và Core Web Vitals
- [Google] Ngưỡng "tốt", đo trên người dùng thật ở bách phân vị 75, tách máy tính và điện thoại:
  LCP ≤ 2,5 giây; INP ≤ 200 ms; CLS ≤ 0,1.
- [Google] Hệ thống xếp hạng có dùng Core Web Vitals, nhưng nội dung phù hợp vẫn quan trọng hơn; đạt điểm tuyệt đối chỉ vì SEO không đáng.
- [Google] Nên có HTTPS, hiển thị tốt trên điện thoại, không quảng cáo hay hộp bật lên che nội dung.
- Plugin không đo tốc độ. Xem báo cáo Core Web Vitals trong Search Console; đừng tự đoán con số.

## Nguồn (đọc ngày 2026-12-25)
- https://developers.google.com/search/docs/fundamentals/how-search-works
- https://developers.google.com/search/docs/crawling-indexing/block-indexing
- https://developers.google.com/search/docs/crawling-indexing/robots/intro
- https://developers.google.com/search/docs/crawling-indexing/consolidate-duplicate-urls
- https://developers.google.com/search/docs/crawling-indexing/sitemaps/overview
- https://developers.google.com/search/docs/crawling-indexing/sitemaps/build-sitemap
- https://developers.google.com/search/docs/crawling-indexing/301-redirects
- https://developers.google.com/search/docs/crawling-indexing/site-move-with-url-changes
- https://developers.google.com/crawling/docs/troubleshooting/http-status-codes
- https://developers.google.com/search/docs/appearance/core-web-vitals
- https://developers.google.com/search/docs/appearance/page-experience
- https://web.dev/articles/vitals
