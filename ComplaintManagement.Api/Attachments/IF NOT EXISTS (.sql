IF NOT EXISTS (
    SELECT 1
    FROM dbo.Organizations
    WHERE Slug = 'isolation-test-org'
)
BEGIN
    INSERT INTO dbo.Organizations
        (Name, Slug, CreatedAt, IsActive)
    VALUES
        ('Isolation Test Organization',
         'isolation-test-org',
         GETUTCDATE(),
         1);
END;

SELECT Id, Name, IsActive
FROM dbo.Organizations
WHERE Slug = 'isolation-test-org';