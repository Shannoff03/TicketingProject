# ClientRequestTracker: deploy and rollback runbook

For a release to an IIS server. Every step is manual. Follow them in order.

## Before the release

1. **Build and test on the development PC**
   - Run `dotnet build`. It must show 0 errors.
   - Run the app with `dotnet run --launch-profile http`.
   - Set the password environment variables, as described in `tests/README.md`.
   - Run the tests from the `tests` folder, one at a time:
     - `python readiness_test.py` must report 56 pass. Run it on a freshly started app: the access-request form allows only 5 posts per 10 minutes.
     - Wait 60 seconds, because the login rate limit is 10 tries per minute.
     - `python sec_test.py` must report 78 pass.
   - Run `client_portal_test.py` and `attack_test.py` against a copy of the database, as described in `tests/README.md`. Both must report 0 fail.
2. **Scan the packages**
   - Run `dotnet list package --vulnerable --include-transitive`.
   - It must report no vulnerable packages.
3. **Publish**
   - Run `dotnet publish -c Release -o <release folder>`.
   - Name the release folder with the date, for example `ClientRequestTracker_2026-12-14`.
4. **Back up the production database** with SQL Server Management Studio or `sqlcmd`:

   ```sql
   BACKUP DATABASE [FMS-VTS_Tracker]
     TO DISK = N'<backup folder>\FMS-VTS_Tracker_pre-release_<date>.bak'
     WITH COPY_ONLY, INIT, CHECKSUM;
   RESTORE VERIFYONLY FROM DISK = N'<backup folder>\FMS-VTS_Tracker_pre-release_<date>.bak' WITH CHECKSUM;
   ```

   - Use a folder that the SQL Server service account can write to, for example the instance `Backup` folder.
   - `RESTORE VERIFYONLY` must report "The backup set on file 1 is valid."
5. **Copy the current site folder** on the server to `<site folder>_previous`.
   - This copy is the code rollback.

## Production settings

Set these in the IIS site or in the app pool environment variables. Do not put them in a file in the repo.

| Setting | Value |
|---|---|
| `ASPNETCORE_ENVIRONMENT` | `Production`. Never `Development` on a server: Development creates the demo accounts with the passwords published in README. |
| `ConnectionStrings__DefaultConnection` | The production connection string. Use Windows authentication, so no password is stored. |
| `Seed__AdminPassword` | Only for a new, empty database. It creates the first `admin` account, which must change its password at first sign-in. Remove the setting after the first sign-in. |
| `AllowedHosts` | The site host name, for example `tracker.fms-tech.com`. The default `*` accepts any host header. |

- If the site is on HTTPS, HSTS and HTTPS redirection switch on automatically outside Development.
- `web.config` is now part of the project and raises the IIS upload limit to 105 MB. It replaces the one in the site folder. If the server's copy holds settings of its own, such as environment variables, copy them across first.
- If the site is on HTTP only, sign-in cookies travel unencrypted. Ask IT for a certificate.

## Release

1. Stop the IIS site, or put `app_offline.htm` in the site folder.
2. Copy the published files over the site folder.
   - Keep `App_Data\attachments`. It holds the uploaded files.
   - Keep the server's `appsettings.Production.json`, if there is one.
3. Start the site.
   - If `Database/Schema.sql` changed, it runs once at startup. It only adds missing tables, columns and indexes, and recreates two triggers. It never deletes data.
   - The app pool account needs only `db_datareader` and `db_datawriter`. That is not enough to change the schema. So start the new build once with an account that owns the database, before you start the site.
4. **Smoke test.** Every check must pass:
   - `GET /health` returns `Healthy` with HTTP 200.
   - Sign in as an admin. The dashboard loads, and its charts show.
   - Open one ticket. Open Users. Open Access Requests.
   - Windows Event Viewer, Application log: there are no new errors from the site.

## Rollback

Do this if a smoke test fails, or users report a blocking error.

1. **Code**
   - Stop the site.
   - Replace the site folder with `<site folder>_previous`.
   - Start the site.
   - Check `/health`.
2. **Database:** restore only if the release damaged data.
   - The schema changes add tables and columns only, so old code still runs against the new schema.
   - A restore loses every change made after the backup. Get approval first.

   ```sql
   ALTER DATABASE [FMS-VTS_Tracker] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
   RESTORE DATABASE [FMS-VTS_Tracker] FROM DISK = N'<backup folder>\FMS-VTS_Tracker_pre-release_<date>.bak' WITH REPLACE, CHECKSUM;
   ALTER DATABASE [FMS-VTS_Tracker] SET MULTI_USER;
   ```

3. Write down what failed, and the time of the rollback.

## Routine operations

- **Backups.** No backup job exists for this database, and the 14 Dec 2026 check found no backup history.
  - Ask the DBA for a nightly full backup.
  - The database uses the FULL recovery model, so the log file grows until a log backup runs. Ask for log backups as well, or switch to the SIMPLE recovery model.
- **Restore drill.** Do this once a quarter. The last drill passed on 14 Dec 2026, with all 11 tables matching and DBCC CHECKDB clean.
  1. Restore the latest backup `WITH MOVE` as `FMS-VTS_Tracker_RestoreTest`.
  2. Compare the row counts with the live database.
  3. Run `DBCC CHECKDB`.
  4. Drop the test database.
- **Logs.**
  - The app writes Information and higher to the Windows Event Log, Application log, source `.NET Runtime`. This covers sign-ins, failed sign-ins, user creation, password resets, activation changes and request approvals and rejections. Ticket changes are recorded in the `dbo.RequestHistory` table.
  - Framework warnings and errors go there too.
- **Monitoring.** Point an uptime monitor at `/health`. It returns 503 when SQL Server cannot be reached.
