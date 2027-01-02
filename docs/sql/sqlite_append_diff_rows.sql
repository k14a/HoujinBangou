-- 差分ファイルの全行（過去情報の行も含む）を corporation_diff_rows に追記する（任意）:
--   houjin file diff_20261208.zip -f csv | sqlite3 -cmd ".parameter set @source_date date('2026-12-08')" houjin.db ".read sqlite_append_diff_rows.sql"
-- 日付は date('...') の形で渡す（引用符だけだと 2026 - 12 - 8 の引き算になる）。
.bail on
BEGIN;
-- .import は空の項目を空文字列として入れるので、一時テーブルに取り込んでから NULL に直して移す。
CREATE TEMP TABLE staging AS SELECT * FROM corporations LIMIT 0;
.import --csv --skip 1 --schema temp /dev/stdin staging
DELETE FROM corporation_diff_rows WHERE source_date = @source_date;  -- 同じファイルを 2 回入れても重複しないように
INSERT INTO corporation_diff_rows SELECT
    @source_date,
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
