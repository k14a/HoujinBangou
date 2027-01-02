-- 全件ファイルで corporations を作り直す（初回や、月末の全件ファイルで取り直すとき）:
--   houjin file 00_zenkoku_all_20261130.zip -f csv | sqlite3 houjin.db ".read sqlite_load_all.sql"
.bail on
BEGIN;
-- .import は空の項目を空文字列として入れるので、一時テーブルに取り込んでから NULL に直して移す。
CREATE TEMP TABLE staging AS SELECT * FROM corporations LIMIT 0;
.import --csv --skip 1 --schema temp /dev/stdin staging
-- houjin が失敗して CSV が空のときは、ここで止めて元のデータを残す。
CREATE TEMP TABLE csv_check (row_count INTEGER NOT NULL, CONSTRAINT csv_is_empty CHECK (row_count > 0));
INSERT INTO csv_check SELECT COUNT(*) FROM staging;
DELETE FROM corporations;
INSERT INTO corporations SELECT
    NULLIF(sequence_number, ''),
    NULLIF(corporate_number, ''),
    NULLIF(process, ''),
    NULLIF(correct, ''),
    NULLIF(update_date, ''),
    NULLIF(change_date, ''),
    NULLIF(name, ''),
    NULLIF(name_image_id, ''),
    NULLIF(kind, ''),
    NULLIF(prefecture_name, ''),
    NULLIF(city_name, ''),
    NULLIF(street_number, ''),
    NULLIF(address_image_id, ''),
    NULLIF(prefecture_code, ''),
    NULLIF(city_code, ''),
    NULLIF(post_code, ''),
    NULLIF(address_outside, ''),
    NULLIF(address_outside_image_id, ''),
    NULLIF(close_date, ''),
    NULLIF(close_cause, ''),
    NULLIF(successor_corporate_number, ''),
    NULLIF(change_cause, ''),
    NULLIF(assignment_date, ''),
    NULLIF(latest, ''),
    NULLIF(en_name, ''),
    NULLIF(en_prefecture_name, ''),
    NULLIF(en_city_name, ''),
    NULLIF(en_address_outside, ''),
    NULLIF(furigana, ''),
    NULLIF(hihyoji, '')
FROM staging;
COMMIT;
