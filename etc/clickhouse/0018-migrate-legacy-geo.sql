ALTER TABLE events
UPDATE country_code = 'CN', region_name = '湖北省', city = '武汉市'
WHERE received_at < toDateTime('2026-12-24 16:30:00')
  AND (country_code != 'CN' OR region_name != '湖北省' OR city != '武汉市');
