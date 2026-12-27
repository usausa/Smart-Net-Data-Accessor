SELECT
    Id,
    Name,
    Type,
    Kind
FROM
    Data
WHERE
    Kind = /*@ kind */0
ORDER BY
    Id
