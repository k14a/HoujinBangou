-- 法人番号の一括ファイルを PostgreSQL に入れるためのテーブル。
-- 列の並びは houjin の CSV 出力（Web-API Ver.4 の XML 要素順）と同じにしてあるので、COPY でそのまま取り込める。

-- 現在の状態（法人番号ごとに 1 行）。全件ファイルで作り、差分ファイルで上書きしていく。
CREATE TABLE corporations (
    sequence_number            integer,
    corporate_number           char(13) PRIMARY KEY,
    process                    char(2)  NOT NULL,
    correct                    boolean  NOT NULL,
    update_date                date,
    change_date                date,
    name                       text,
    name_image_id              text,
    kind                       char(3),
    prefecture_name            text,
    city_name                  text,
    street_number              text,
    address_image_id           text,
    prefecture_code            char(2),
    city_code                  char(3),
    post_code                  char(7),
    address_outside            text,
    address_outside_image_id   text,
    close_date                 date,
    close_cause                char(2),
    successor_corporate_number char(13),
    change_cause               text,
    assignment_date            date,
    latest                     boolean  NOT NULL,
    en_name                    text,
    en_prefecture_name         text,
    en_city_name               text,
    en_address_outside         text,
    furigana                   text,
    hihyoji                    boolean  NOT NULL
);

-- 差分ファイルの全行をそのまま貯める（任意）。どの差分ファイルの行かを source_date に持つ。
CREATE TABLE corporation_diff_rows (
    source_date date NOT NULL,
    LIKE corporations
);
CREATE INDEX ON corporation_diff_rows (corporate_number);
