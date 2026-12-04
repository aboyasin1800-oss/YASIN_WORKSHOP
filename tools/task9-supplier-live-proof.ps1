$ErrorActionPreference = 'Stop'

$server = 'YASIN-YASIN\SQLEXPRESS'
$dbName = 'YASIN_WORKSHOP_ES_VALIDATION'
$baseUrl = 'http://127.0.0.1:5200'

Write-Host '=== TASK 9 LIVE SUPPLIER PROOF ==='

try {
    $identity = Invoke-RestMethod -Uri ($baseUrl + '/api/identity') -Method Get -TimeoutSec 20
    Write-Host ('IDENTITY_ALLOWED=' + $identity.isAllowed)
    Write-Host ('IDENTITY_DATABASE=' + $identity.databaseIdentity)
    if (-not $identity.isAllowed -or $identity.databaseIdentity -ne $dbName) {
        throw "Live identity mismatch: $($identity.databaseIdentity)"
    }
}
catch {
    throw "Identity endpoint verification failed: $($_.Exception.Message)"
}

$seedSql = @'
DECLARE @roleId UNIQUEIDENTIFIER;
DECLARE @userId UNIQUEIDENTIFIER;
DECLARE @permissionId UNIQUEIDENTIFIER;

SELECT @roleId = Id FROM dbo.roles WHERE Name = 'Task 9 Supplier Proof';
IF @roleId IS NULL
BEGIN
    SET @roleId = NEWID();
    INSERT dbo.roles (Id, Name, Description, IsActive, CreatedAt, UpdatedAt)
    VALUES (@roleId, 'Task 9 Supplier Proof', 'Live supplier operational and financial validation role', 1, SYSUTCDATETIME(), SYSUTCDATETIME());
END;

SELECT @userId = Id FROM dbo.users WHERE UserName = 'task9-supplier-proof-user';
IF @userId IS NULL
BEGIN
    SET @userId = NEWID();
    INSERT dbo.users (Id, UserName, DisplayName, Email, PasswordHash, SecurityStamp, IsActive, CreatedAt, UpdatedAt)
    VALUES (@userId, 'task9-supplier-proof-user', 'Task 9 Supplier Proof User', 'task9-supplier-proof@example.test', 'seeded-live-proof-user', NEWID(), 1, SYSUTCDATETIME(), SYSUTCDATETIME());
END;

IF NOT EXISTS (SELECT 1 FROM dbo.user_roles WHERE UserId = @userId AND RoleId = @roleId)
    INSERT dbo.user_roles (Id, UserId, RoleId, CreatedAt)
    VALUES (NEWID(), @userId, @roleId, SYSUTCDATETIME());

DECLARE permission_cursor CURSOR FAST_FORWARD FOR
SELECT Code, Description FROM (VALUES
    ('suppliers.read', 'Read supplier operational records.'),
    ('suppliers.write', 'Create and update supplier operational records.'),
    ('supplier_invoices.read', 'Read supplier invoices and statements.'),
    ('supplier_invoices.create', 'Create and reverse supplier invoices.'),
    ('supplier_payments.read', 'Read supplier payments and allocations.'),
    ('supplier_payments.create', 'Create and reverse supplier payments.'),
    ('development.operational_reset', 'Preview development operational reset.')
) AS PermissionSeed(Code, Description);

DECLARE @code nvarchar(128);
DECLARE @description nvarchar(512);
OPEN permission_cursor;
FETCH NEXT FROM permission_cursor INTO @code, @description;
WHILE @@FETCH_STATUS = 0
BEGIN
    SELECT @permissionId = Id FROM dbo.permissions WHERE Code = @code;
    IF @permissionId IS NULL
    BEGIN
        SET @permissionId = NEWID();
        INSERT dbo.permissions (Id, Code, Description, IsActive, CreatedAt, UpdatedAt)
        VALUES (@permissionId, @code, @description, 1, SYSUTCDATETIME(), SYSUTCDATETIME());
    END;

    IF NOT EXISTS (SELECT 1 FROM dbo.role_permissions WHERE RoleId = @roleId AND PermissionId = @permissionId)
        INSERT dbo.role_permissions (Id, RoleId, PermissionId, CreatedAt)
        VALUES (NEWID(), @roleId, @permissionId, SYSUTCDATETIME());

    SET @permissionId = NULL;
    FETCH NEXT FROM permission_cursor INTO @code, @description;
END;
CLOSE permission_cursor;
DEALLOCATE permission_cursor;

SELECT 'task9-supplier-proof-user' AS AuthUser;
'@

$authRows = Invoke-Sqlcmd -ServerInstance $server -Database $dbName -Query $seedSql -OutputAs DataRows
$authUser = 'task9-supplier-proof-user'
$headers = @{ 'X-User-Name' = $authUser }
Write-Host ('AUTHORIZED_USER=' + $authUser)

$suffix = [Guid]::NewGuid().ToString('N').Substring(0, 10)
$supplierCode = 'SUP-T9-LIVE-' + $suffix
$sameName = 'Task 9 Live Supplier ' + $suffix

$createSupplierBody = @{
    supplierCode = $supplierCode
    name = $sameName
    contactName = 'Task 9 Live Proof'
    phone = '0550000001'
    whatsApp = '0550000001'
    email = 'task9-$suffix@example.test'
    supplierType = 'General'
    status = 'Active'
    isArchived = $false
    notes = 'Created by Task 9 live proof'
} | ConvertTo-Json -Compress

try {
    $supplierResponse = Invoke-RestMethod -Uri ($baseUrl + '/api/suppliers') -Method Post -Headers $headers -ContentType 'application/json' -Body $createSupplierBody -TimeoutSec 20
    Write-Host ('SUPPLIER_CREATED=' + $supplierResponse.id)
    Write-Host ('SUPPLIER_CODE=' + $supplierResponse.supplierCode)
}
catch {
    throw "Create supplier failed: $($_.Exception.Message)"
}

$supplierId = $supplierResponse.id

$sameNameSecondCode = 'SUP-T9-SAME-' + $suffix
$createSameNameBody = @{
    supplierCode = $sameNameSecondCode
    name = $sameName
    contactName = 'Same Name Proof'
    phone = '0550000002'
    supplierType = 'Material'
    status = 'Active'
    isArchived = $false
} | ConvertTo-Json -Compress

try {
    $sameNameResponse = Invoke-RestMethod -Uri ($baseUrl + '/api/suppliers') -Method Post -Headers $headers -ContentType 'application/json' -Body $createSameNameBody -TimeoutSec 20
    Write-Host ('SAME_NAME_ALLOWED=' + $sameNameResponse.id)
}
catch {
    throw "Same-name supplier contract failed: $($_.Exception.Message)"
}

try {
    Invoke-RestMethod -Uri ($baseUrl + '/api/suppliers') -Method Post -Headers $headers -ContentType 'application/json' -Body $createSupplierBody -TimeoutSec 20 | Out-Null
    Write-Host 'DUPLICATE_SUPPLIER_CODE=UNEXPECTED_SUCCESS'
}
catch {
    Write-Host ('DUPLICATE_SUPPLIER_CODE=REJECTED:' + $_.Exception.Message)
}

$invoiceIdempotency = 'task9-invoice-' + $suffix
$invoiceNumber = 'T9-PINV-' + $suffix
$invoiceBody = @{
    invoiceNumber = $invoiceNumber
    operationDate = '2026-12-05T00:00:00Z'
    currency = 'SAR'
    reference = 'TASK9-LIVE-INVOICE'
    notes = 'Live Task 9 supplier proof with multiple lines'
    idempotencyKey = $invoiceIdempotency
    lines = @(
        @{ description = 'Live fabric line'; quantity = 10; unitPrice = 12.5000 },
        @{ description = 'Live thread line'; quantity = 4; unitPrice = 5.2500 }
    )
} | ConvertTo-Json -Compress -Depth 8

$invoiceHeaders = @{ 'X-User-Name' = $authUser; 'Idempotency-Key' = $invoiceIdempotency }
try {
    $invoiceResponse = Invoke-RestMethod -Uri ($baseUrl + '/api/suppliers/' + $supplierId + '/invoices') -Method Post -Headers $invoiceHeaders -ContentType 'application/json' -Body $invoiceBody -TimeoutSec 20
    Write-Host ('INVOICE_CREATED=' + $invoiceResponse.invoice.id)
    Write-Host ('INVOICE_TOTAL=' + $invoiceResponse.invoice.totalAmount)
}
catch {
    throw "Create supplier invoice failed: $($_.Exception.Message)"
}

$invoiceId = $invoiceResponse.invoice.id

try {
    $invoiceReplay = Invoke-RestMethod -Uri ($baseUrl + '/api/suppliers/' + $supplierId + '/invoices') -Method Post -Headers $invoiceHeaders -ContentType 'application/json' -Body $invoiceBody -TimeoutSec 20
    Write-Host ('INVOICE_REPLAY=' + $invoiceReplay.message)
}
catch {
    throw "Invoice replay failed: $($_.Exception.Message)"
}

$paymentIdempotency = 'task9-payment-' + $suffix
$paymentBody = @{
    operationDate = '2026-12-05T00:00:00Z'
    amount = 80
    currency = 'SAR'
    reference = 'TASK9-LIVE-PAYMENT'
    notes = 'Live allocation proof'
    idempotencyKey = $paymentIdempotency
} | ConvertTo-Json -Compress

$paymentHeaders = @{ 'X-User-Name' = $authUser; 'Idempotency-Key' = $paymentIdempotency }
try {
    $paymentResponse = Invoke-RestMethod -Uri ($baseUrl + '/api/suppliers/' + $supplierId + '/payments') -Method Post -Headers $paymentHeaders -ContentType 'application/json' -Body $paymentBody -TimeoutSec 20
    Write-Host ('PAYMENT_CREATED=' + $paymentResponse.payment.id)
    Write-Host ('PAYMENT_ALLOCATION_COUNT=' + $paymentResponse.payment.allocations.Count)
}
catch {
    throw "Create supplier payment failed: $($_.Exception.Message)"
}

$paymentId = $paymentResponse.payment.id

try {
    $paymentReplay = Invoke-RestMethod -Uri ($baseUrl + '/api/suppliers/' + $supplierId + '/payments') -Method Post -Headers $paymentHeaders -ContentType 'application/json' -Body $paymentBody -TimeoutSec 20
    Write-Host ('PAYMENT_REPLAY=' + $paymentReplay.message)
}
catch {
    throw "Payment replay failed: $($_.Exception.Message)"
}

try {
    $statement = Invoke-RestMethod -Uri ($baseUrl + '/api/suppliers/' + $supplierId + '/statement') -Method Get -Headers $headers -TimeoutSec 20
    Write-Host ('STATEMENT_TOTAL_INVOICED=' + $statement.totalInvoiced)
    Write-Host ('STATEMENT_TOTAL_PAYMENTS=' + $statement.totalPayments)
    Write-Host ('STATEMENT_DERIVED_BALANCE=' + $statement.derivedBalance)
    Write-Host ('STATEMENT_OUTSTANDING=' + $statement.outstandingBalance)
}
catch {
    throw "Supplier statement failed: $($_.Exception.Message)"
}

try {
    $unauthorized = Invoke-RestMethod -Uri ($baseUrl + '/api/suppliers/' + $supplierId + '/statement') -Method Get -Headers @{ 'X-User-Name' = 'task9-unauthorized-user' } -TimeoutSec 20
    Write-Host 'UNAUTHORIZED_ACCESS=UNEXPECTED_SUCCESS'
}
catch {
    Write-Host ('UNAUTHORIZED_ACCESS=REJECTED:' + $_.Exception.Message)
}

try {
    $resetPreview = Invoke-RestMethod -Uri ($baseUrl + '/api/development/reset-operational-data/preview') -Method Get -Headers $headers -TimeoutSec 20
    $supplierTable = $resetPreview.tables | Where-Object { $_.tableName -eq 'suppliers' }
    $invoiceTable = $resetPreview.tables | Where-Object { $_.tableName -eq 'supplier_invoices' }
    $paymentTable = $resetPreview.tables | Where-Object { $_.tableName -eq 'supplier_payments' }
    $allocationTable = $resetPreview.tables | Where-Object { $_.tableName -eq 'supplier_payment_allocations' }
    $lineTable = $resetPreview.tables | Where-Object { $_.tableName -eq 'supplier_invoice_lines' }
    Write-Host ('RESET_PREVIEW_SUPPLIER=' + ($supplierTable.isResettable))
    Write-Host ('RESET_PREVIEW_INVOICE=' + ($invoiceTable.isResettable))
    Write-Host ('RESET_PREVIEW_PAYMENT=' + ($paymentTable.isResettable))
    Write-Host ('RESET_PREVIEW_ALLOCATION=' + ($allocationTable.isResettable))
    Write-Host ('RESET_PREVIEW_LINE=' + ($lineTable.isResettable))
}
catch {
    throw "Reset preview failed: $($_.Exception.Message)"
}

$dbQuery = @"
SET NOCOUNT ON;
SELECT COUNT(*) AS SupplierCount FROM dbo.suppliers WHERE SupplierCode IN ('$supplierCode','$sameNameSecondCode');
SELECT COUNT(*) AS InvoiceCount FROM dbo.supplier_invoices WHERE SupplierId = '$supplierId' AND InvoiceNumber = '$invoiceNumber';
SELECT COUNT(*) AS InvoiceLineCount FROM dbo.supplier_invoice_lines l INNER JOIN dbo.supplier_invoices i ON i.Id=l.InvoiceId WHERE i.SupplierId='$supplierId' AND i.InvoiceNumber='$invoiceNumber';
SELECT COUNT(*) AS PaymentCount FROM dbo.supplier_payments WHERE Id='$paymentId';
SELECT COUNT(*) AS AllocationCount FROM dbo.supplier_payment_allocations WHERE PaymentId='$paymentId' AND Status='Allocated';
SELECT COUNT(*) AS AuditCount FROM dbo.audit_log WHERE EntityName IN ('supplier_invoices','supplier_payments') AND EntityId IN ('$invoiceId','$paymentId');
SELECT COUNT(*) AS SameNameCount FROM dbo.suppliers WHERE Name='$($sameName.Replace("'", "''"))';
SELECT i.SupplierId, i.Id AS InvoiceId, i.TotalAmount, p.Id AS PaymentId, p.Amount,
       (SELECT COALESCE(SUM(a.Amount),0) FROM dbo.supplier_payment_allocations a WHERE a.InvoiceId=i.Id AND a.Status='Allocated') AS AllocatedAmount
FROM dbo.supplier_invoices i
LEFT JOIN dbo.supplier_payments p ON p.SupplierId=i.SupplierId
WHERE i.SupplierId='$supplierId';
"@

$dbRows = Invoke-Sqlcmd -ServerInstance $server -Database $dbName -Query $dbQuery -OutputAs DataRows
$dbRows | Format-Table -AutoSize

Write-Host '=== TASK 9 LIVE SUPPLIER PROOF COMPLETE ==='
