-- 仅保存已授权预览和缩略图解码时获得的原图像素总量, 旧缓存不触发额外读取
ALTER TABLE renders ADD COLUMN pixels INTEGER CHECK(pixels BETWEEN 1 AND 120000000);
CREATE TABLE display_filters(
 account INTEGER PRIMARY KEY,
 min_pixels INTEGER NOT NULL CHECK(min_pixels BETWEEN 0 AND 2147483647),
 max_pixels INTEGER NOT NULL CHECK(max_pixels=0 OR max_pixels BETWEEN min_pixels AND 2147483647),
 min_kib INTEGER NOT NULL CHECK(min_kib BETWEEN 0 AND 2147483647),
 max_kib INTEGER NOT NULL CHECK(max_kib=0 OR max_kib BETWEEN min_kib AND 2147483647)
);
