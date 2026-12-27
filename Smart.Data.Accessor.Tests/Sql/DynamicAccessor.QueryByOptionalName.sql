SELECT
    Id,
    Name,
    Type,
    Kind
FROM
    Data
/*% if (IsNotEmpty(name)) { */
WHERE
    Name = /*@ name */'a'
/*% } */
