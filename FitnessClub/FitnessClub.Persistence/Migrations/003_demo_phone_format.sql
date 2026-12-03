-- Correct the original three demo phone numbers without changing other customers.
UPDATE customers
SET phone = '+' || phone
WHERE (id, phone) IN (
    ('19da01a1-adb7-45eb-ae6f-c9696c21e48f'::uuid, '70000000001'),
    ('88703477-e897-4fe6-bac6-2f3633d2d827'::uuid, '70000000002'),
    ('547846a8-53a3-4bdb-8c9d-70d78e57605b'::uuid, '70000000003')
);
