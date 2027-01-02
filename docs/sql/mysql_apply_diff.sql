-- 差分ファイルを corporations に反映する。houjin の CSV 出力を mysql の標準入力に流し込む:
--   houjin file diff_20261208.zip --latest-only -f csv | mysql --local-infile=1 データベース名 -e "source mysql_apply_diff.sql"
-- --latest-only で法人ごとに最新の 1 行だけにしてあるので、法人番号で置き換えるだけでよい。
SET SESSION sql_mode = 'TRADITIONAL';

-- CSV をいったん文字列のまま取り込む。LOAD DATA LOCAL は不正な値があっても警告だけで続けるので、
-- 型や重複の確認は、このあとの INSERT（strict モード）で行う。空の項目は NULL にする。
CREATE TEMPORARY TABLE staging (
    sequence_number            text,
    corporate_number           text,
    process                    text,
    correct                    text,
    update_date                text,
    change_date                text,
    name                       text,
    name_image_id              text,
    kind                       text,
    prefecture_name            text,
    city_name                  text,
    street_number              text,
    address_image_id           text,
    prefecture_code            text,
    city_code                  text,
    post_code                  text,
    address_outside            text,
    address_outside_image_id   text,
    close_date                 text,
    close_cause                text,
    successor_corporate_number text,
    change_cause               text,
    assignment_date            text,
    latest                     text,
    en_name                    text,
    en_prefecture_name         text,
    en_city_name               text,
    en_address_outside         text,
    furigana                   text,
    hihyoji                    text
) DEFAULT CHARACTER SET utf8mb4 COLLATE utf8mb4_bin;
LOAD DATA LOCAL INFILE '/dev/stdin' INTO TABLE staging
    CHARACTER SET utf8mb4
    FIELDS TERMINATED BY ',' OPTIONALLY ENCLOSED BY '"' ESCAPED BY ''
    LINES TERMINATED BY '\r\n'
    IGNORE 1 LINES;

START TRANSACTION;
DELETE c FROM corporations c JOIN staging s ON c.corporate_number = s.corporate_number;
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
DROP TEMPORARY TABLE staging;
