---
name: seo-structured-data
description: "Dữ liệu có cấu trúc (schema, JSON-LD), kết quả nhiều định dạng, sao đánh giá; FAQ và HowTo không còn hiển thị trên Google."
---
# Dữ liệu có cấu trúc

**[Google]** tài liệu Google; **[Plugin]** Ecomcx SEO; **[Kinh nghiệm]** thông lệ.

## Quy tắc chung
- [Google] Khuyên dùng JSON-LD. Đánh dấu đúng KHÔNG bảo đảm được hiển thị kiểu đặc biệt.
- [Google] Chỉ đánh dấu điều người đọc nhìn thấy trên trang; đúng, không gây hiểu lầm, không đánh giá giả, nội dung còn hiệu lực.
- [Google] Ít thuộc tính nhưng đầy đủ và chính xác tốt hơn nhiều thuộc tính sơ sài.
- [Google] Vi phạm có thể bị xử phạt thủ công: mất quyền hiện kết quả đặc biệt (không ảnh hưởng thứ hạng tìm kiếm web).
- [Google] Article, Organization không có thuộc tính bắt buộc; loại khác phải đủ thuộc tính bắt buộc ghi ở trang của loại đó.
- Kiểm bằng Rich Results Test trước khi kết luận.

## FAQ và HowTo — nói thật với người dùng
- [Google] Kết quả FAQ: từ 2023 chỉ còn cho trang chính phủ, y tế uy tín; từ 07/05/2026 ngừng hiển thị hẳn.
- [Google] Kết quả HowTo đã ngừng trên cả điện thoại lẫn máy tính (2023).
- Schema FAQ, HowTo vẫn hợp lệ theo schema.org và không gây hại, nhưng đừng hứa nó làm kết quả Google to hơn.
  Mục hỏi đáp chỉ nên viết khi giúp ích người đọc.

## Sao đánh giá
- [Google] Doanh nghiệp tự đăng đánh giá về chính mình trên trang dùng LocalBusiness hay Organization (kể cả nhúng từ Google, Facebook) không đủ điều kiện hiện sao.
- [Google] Không gộp đánh giá lấy từ website khác. Không đánh giá giả; đánh giá có nhận quyền lợi phải ghi rõ.
- Không bao giờ tự tạo điểm, số lượt đánh giá cho schema.

## Trong plugin
- [Plugin] Tự xuất Organization/Person, WebSite, WebPage, Article, BreadcrumbList; thêm schema riêng cho từng bài
  (Product, LocalBusiness, Event, Recipe, FAQ, HowTo…) ở hộp SEO; `[ecx_faq]` hiển thị câu hỏi đã khai.
- Không để giao diện in thêm JSON-LD trùng với plugin.

## Nguồn (đọc ngày 2026-12-25)
- https://developers.google.com/search/docs/appearance/structured-data/intro-structured-data
- https://developers.google.com/search/docs/appearance/structured-data/sd-policies
- https://developers.google.com/search/docs/appearance/structured-data/search-gallery
- https://developers.google.com/search/docs/appearance/structured-data/article
- https://developers.google.com/search/docs/appearance/structured-data/organization
- https://developers.google.com/search/docs/appearance/structured-data/review-snippet
- https://developers.google.com/search/blog/2023/08/howto-faq-changes
- https://developers.google.com/search/updates
- https://schema.org/FAQPage
