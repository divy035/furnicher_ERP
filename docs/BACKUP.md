# Backup and restore

The database holds **all your customer, khata, invoice and payment records**. If the computer breaks or the database is damaged and you have no backup, that data is gone. A backup is a single `.bak` file that SQL Server can turn back into the full database.

Two PowerShell scripts in the project folder do this safely:

| Script | What it does | Can it damage anything? |
|---|---|---|
| `backup-database.ps1` | Makes a `.bak` file and checks that it is readable | No. It only **reads** the database. |
| `restore-database.ps1` | Builds a database from a `.bak` file | By default it creates a **new, separate** database and does not touch your live one. Replacing the live database needs an extra switch (`-ReplaceExisting`). |

## 1. Make a backup

Open PowerShell (any folder) and run:

```powershell
& "C:\Furnicher ERP\backup-database.ps1"
```

- Default database: `FurnitureBusiness_Dev` on `(localdb)\MSSQLLocalDB`.
- Default folder: `backups` inside the project, for example `backups\FurnitureBusiness_Dev_20261208_101500.bak`. The file name has the date and time, so older backups are never overwritten.
- It uses `BACKUP ... WITH CHECKSUM` (SQL Server checks every page as it writes) and then `RESTORE VERIFYONLY` (checks the file can be restored). You will see `Backup finished and verified` when both pass.

Choose another database or folder:

```powershell
& "C:\Furnicher ERP\backup-database.ps1" -Database FurnitureBusiness_Dev -BackupFolder "D:\FurnitureBackups"
```

You can run it while the API is running.

### Keep the backup somewhere else too

A backup that sits on the same computer does not help if the computer is lost, stolen or the disk fails. After each backup, **copy the `.bak` file to another place**: a USB drive, another computer, or a cloud folder (Google Drive, OneDrive).

### The backup file is sensitive

It contains every customer's name, phone number and money records, and the (hashed) login data. So:

- never put it in Git (the `backups` folder and `*.bak` files are git-ignored),
- never send it by e-mail or chat,
- if you store it in the cloud, use a private folder or a password-protected archive.

### How often?

| Situation | Suggestion |
|---|---|
| Real business use | **Every day** after closing the shop, and always before any update or migration |
| Testing | Whenever you have data you do not want to lose |

Keep at least the last 7 daily backups and one backup per month. Delete older ones yourself; the script never deletes anything.

## 2. Restore a backup

### Safe way: look at the old data in a separate copy (recommended first)

```powershell
& "C:\Furnicher ERP\restore-database.ps1" -BackupFile "C:\Furnicher ERP\backups\FurnitureBusiness_Dev_20261208_101500.bak"
```

This creates a new database called `FurnitureBusiness_Dev_Restored`. Your live database is not touched. If a database with that name already exists, the script stops and changes nothing.

To use the restored copy with the API, set the connection string to the new database name. For example, in PowerShell before starting the API:

```powershell
$env:ConnectionStrings__DefaultConnection = "Server=(localdb)\MSSQLLocalDB;Database=FurnitureBusiness_Dev_Restored;Trusted_Connection=True;TrustServerCertificate=True"
```

Pick another name with `-TargetDatabase`:

```powershell
& "C:\Furnicher ERP\restore-database.ps1" -BackupFile "<file>" -TargetDatabase FurnitureBusiness_CheckOldData
```

### Replacing the live database (only after a disaster)

> **Warning:** this removes everything saved after the backup was made. Do it only when the live database is broken or you really want to go back in time.

1. **Stop the API** (Shift+F5 in Visual Studio, or Ctrl+C in the terminal).
2. **Make a fresh backup first** (section 1), even if the database looks damaged. It may still be useful.
3. Run:

```powershell
& "C:\Furnicher ERP\restore-database.ps1" -BackupFile "<file>" -TargetDatabase FurnitureBusiness_Dev -ReplaceExisting
```

4. Start the API and check `GET /api/v1/health`, then log in and open a customer's khata.

Notes:

- The database name may contain only letters, numbers and underscore. The script refuses anything else.
- The script closes any open connections to the database it replaces, and sets it back to normal use afterwards, even if the restore fails.
- If a replace-restore fails, SQL Server may leave that database in a "Restoring" state. Do not panic: read the red error text, keep the `.bak` file, and run the restore again (or restore into a new name with the safe way above).

## 3. Check that a backup really works (do this now and then)

A backup you have never restored is only a hope. Once a month:

1. Restore the newest backup into a separate copy (the safe way above).
2. Compare a few numbers with the live system, for example the **total due** in `GET /api/v1/reports/outstanding` (`summary.totalDue`) and the number of customers.
3. Delete the copy when done (in SSMS, right-click the database → Delete, or `DROP DATABASE FurnitureBusiness_Dev_Restored` after connecting to `master`). Only delete the copy you restored, never your live database.

### What was checked in Phase 8

Both scripts were run on this machine against the development database and against the test database (which contains many sample customers, invoices, payments and reversals):

- the backup finished and `RESTORE VERIFYONLY` passed;
- the backup was restored into a new `_Restored` database;
- every table had the **same row count and the same checksum** as the live database;
- the sum of all ledger balances was **equal** on the live database and the restored copy;
- restoring onto an existing name without `-ReplaceExisting` was refused and changed nothing.

The restored copies were deleted afterwards.

### What was checked in Phase 12 (end-to-end, every time `run-e2e.ps1` runs)

On a throw-away database filled by the real browser tests (customers, items, invoices, payments, reversals, 25 invoices and 25 receipts created at the same moment, and more):

- `backup-database.ps1` made a backup and verified it (`CHECKSUM` and `RESTORE VERIFYONLY`);
- `restore-database.ps1` restored it into a **new** database (`FurnitureBusiness_E2E_Restored`) and left the original alone;
- **all 20 tables** had the same row count and the same row checksums in the original and the copy;
- the program was started on the restored copy: the same admin could log in, and the API showed the same customers, items, invoices, receipts and the same report totals (outstanding, sales, receipts) as before the backup.

This was done on SQL Server LocalDB. On a real SQL Server there are two more things to set up and test (the account that runs the script needs backup permission, and the SQL Server service account must be able to write into the backup folder); see [DEPLOYMENT.md](DEPLOYMENT.md), section 4. **Always make a backup before an upgrade** (DEPLOYMENT.md, section 8); it is also the rollback.

## 4. Who is responsible for what

| Task | Owner |
|---|---|
| Run the backup script and copy the file off the computer | Shop owner or whoever the owner names |
| Check a restore once a month | Shop owner / person who set the system up |
| Protect the backup files (private folder, no e-mail) | Everyone who can open them |
| Decide how long old backups are kept | Shop owner. Accounting records are normally kept for several years; ask your accountant for the legal period. |
| Production backups (automatic schedule, encrypted off-site copy) | **Not set up yet.** Until then the owner (or the person named) runs the backup script daily and before every upgrade |

## 5. Not covered yet

- **Automatic daily backups** (Windows Task Scheduler or SQL Server Agent) and **encryption of backup files** are **still not set up** after Phase 12. Until then the backup is manual. When you set up a schedule, test it once (the task really ran, a new `.bak` file appeared, the script said it was verified) and keep a copy on another drive.
- **Point-in-time recovery** (restoring to a minute before a mistake) needs the full recovery model and log backups. A small shop does not usually need this; a daily full backup plus the ledger reversal rules in the app are enough for now.
- LocalDB is for development. A real shop deployment should use SQL Server Express/Standard on the shop computer or a server ([DEPLOYMENT.md](DEPLOYMENT.md)).
