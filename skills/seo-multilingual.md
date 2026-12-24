---
name: seo-multilingual
description: "SEO đa ngôn ngữ và đa khu vực: hreflang, x-default, canonical giữa các bản dịch, chuyển người dùng theo ngôn ngữ."
---
# Đa ngôn ngữ (hreflang)

**[Google]** tài liệu Google; **[Plugin]** Ecomcx SEO và Ecomweb; **[Kinh nghiệm]** thông lệ.

## hreflang
- [Google] Mỗi bản liệt kê chính nó và mọi bản khác, URL đầy đủ; hai trang không trỏ lại nhau thì bị bỏ qua.
- [Google] Mã: ngôn ngữ ISO 639-1, tuỳ chọn thêm vùng ISO 3166-1 (`vi`, `en-GB`). `x-default` cho người không khớp bản nào.
- [Google] Khai bằng thẻ HTML, header HTTP hoặc sitemap — giá trị như nhau, chọn một là đủ.
- [Google] Google không dựa vào hreflang hay `lang` để biết ngôn ngữ trang; nó đọc nội dung.

## Nội dung và canonical
- [Google] Mỗi ngôn ngữ một URL riêng; đừng chỉ đổi theo cookie hay cài đặt trình duyệt.
- [Google] Canonical của mỗi bản trỏ tới trang cùng ngôn ngữ, đừng trỏ bản dịch về bản gốc.
- [Google] Chỉ dịch khung trang mà giữ nguyên nội dung thì các bản bị coi là trùng.
- [Google] Không tự chuyển hướng người xem sang ngôn ngữ đoán được; đặt liên kết chọn ngôn ngữ.
- [Kinh nghiệm] Tiêu đề, mô tả, từ khoá, đường dẫn viết riêng cho từng ngôn ngữ, không dịch máy từng chữ; tìm cụm người bản địa dùng.

## Trong Ecomweb
- [Plugin] Ecomweb tự xuất hreflang (kèm x-default) cho các bản dịch đã liên kết và đưa vào sitemap; không chèn tay thẻ hreflang.
- [Plugin] Điểm SEO, cảnh báo trùng từ khoá xét theo từng bài; bản dịch cần điền ô SEO riêng.

## Nguồn (đọc ngày 2026-12-25)
- https://developers.google.com/search/docs/specialty/international/localized-versions
- https://developers.google.com/search/docs/specialty/international/managing-multi-regional-sites
- https://developers.google.com/search/docs/crawling-indexing/consolidate-duplicate-urls
