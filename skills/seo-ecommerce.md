---
name: seo-ecommerce
description: "SEO cửa hàng trực tuyến: trang sản phẩm, danh mục, biến thể, phân trang, bộ lọc, hết hàng, dữ liệu Product."
---
# SEO cửa hàng

**[Google]** tài liệu Google; **[Plugin]** Ecomcx SEO; **[Kinh nghiệm]** thông lệ.

## Cấu trúc
- [Google] Menu → danh mục → danh mục con → sản phẩm, bằng liên kết `<a href>`. Sản phẩm chỉ tìm được qua ô tìm kiếm thì Google khó thấy.
- [Google] Muốn nhấn sản phẩm bán chạy: liên kết tới nó từ trang chủ, bài viết.
- [Google] Đường dẫn có chữ mô tả; mỗi biến thể cần tách có URL riêng (đường dẫn hoặc `?color=`), canonical về URL không tham số.
- [Google] Danh mục rỗng: noindex, hoặc trả 404 nếu đã gỡ khỏi điều hướng.

## Phân trang và bộ lọc
- [Google] Mỗi trang trong dãy có URL và canonical riêng (không canonical tất cả về trang 1); liên kết tuần tự; không dùng `#` cho số trang.
- [Google] Google không còn dùng `rel=next/prev`. Trang trong dãy được phép trùng tiêu đề, mô tả.
- [Google] Tránh để trang lọc, sắp xếp lại bị lập chỉ mục (noindex hoặc chặn thu thập mẫu URL đó).
- [Google] Nút "xem thêm", cuộn vô hạn: Google không bấm nút, cần liên kết tới các trang.

## Trang sản phẩm
- [Google] Mô tả riêng cho từng sản phẩm, gom giá, thông số chính; tiêu đề phân biệt được các sản phẩm.
- [Google] Chép nguyên mô tả của hãng/nơi khác kèm liên kết tiếp thị là nội dung liên kết mỏng.
- [Google] Schema Product (giá, tình trạng còn hàng, đánh giá thật) làm trang đủ điều kiện hiện thêm thông tin; nguồn cấp Merchant Center bổ sung cho nhau.
- [Kinh nghiệm] Hết hàng tạm thời: giữ trang, ghi rõ, gợi ý mẫu khác. Ngừng bán hẳn: chuyển hướng tới sản phẩm thay thế đúng loại, không có thì để 404.
- Không bịa giá, tồn kho, bảo hành, đánh giá.

## Trong plugin
- [Plugin] Thêm schema Product cho bài/sản phẩm ở hộp SEO; mẫu tiêu đề/mô tả theo từng loại nội dung.

## Nguồn (đọc ngày 2026-12-25)
- https://developers.google.com/search/docs/specialty/ecommerce/help-google-understand-your-ecommerce-site-structure
- https://developers.google.com/search/docs/specialty/ecommerce/designing-a-url-structure-for-ecommerce-sites
- https://developers.google.com/search/docs/specialty/ecommerce/pagination-and-incremental-page-loading
- https://developers.google.com/search/docs/specialty/ecommerce/include-structured-data-relevant-to-ecommerce
- https://developers.google.com/search/docs/appearance/structured-data/product
- https://developers.google.com/search/docs/essentials/spam-policies
- https://developers.google.com/search/docs/appearance/snippet
