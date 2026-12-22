# Inception.Client

Independent .NET 10 Docker application with a plain HTML/CSS/JavaScript client and a same-origin API. No Nginx, Node build, database, or rclone. Google Drive uses `Google.Apis.Drive.v3`.

## Deployment (delta)

1. Apply the included changed files to the existing `inception-discovery` repository and push. Its updated API is required by Client. Existing data and active model are preserved; Discovery workers must be restarted after its redeployment.
2. Create a separate GitHub repository named `inception-client`. Copy this folder into its Git root. Set `origin`, then run on Windows PowerShell:

   ```powershell
   Copy-Item .env.example .env
   notepad .env
   gh auth login
   powershell.exe -ExecutionPolicy Bypass -File .\import-secrets.ps1
   ```

   The script imports `SSH_HOST`, `SSH_USER` and `SSH_PRIVATE_KEY` from `.env` into the repository containing the script. It uses its `origin` and has no hardcoded repository owner. Do not commit `.env`. As requested for the other pipelines, SSH host identity verification is disabled. Browser authentication and Google Drive credentials are NOT GitHub secrets.
3. Client does not require an API token or a settings file. If Discovery has its own `ApiToken`, optionally create `~/inception-data/client/settings.json` with the following content (otherwise no file is required):

   ```json
   {
     "Discovery": { "ApiToken": "DISCOVERY_TOKEN" }
   }
   ```

   Protect this optional file with `chmod 600`. An old top-level Client `ApiToken` is ignored and can be removed.
4. Commit/push the Client repository. Its workflow detects the VM architecture, selects the corresponding native runner, builds and tests the Docker image, transfers it over SSH and verifies health on the VM. No changes to the Application and Communication repositories. All containers retain the common `/data` bind mount, with private configuration directories. No persistent data needs to be removed.
5. Open `http://10.0.0.238:8084/` over WireGuard (replace the address if different). The UI loads immediately without login. Docker publishes 8084 on all host interfaces, without a hardcoded IP. Restrict access to VPN/trusted networks with firewall rules; do not expose this HTTP management UI publicly. All reachable clients can manage workers, access vacancies and modify files or trigger Drive transfers without authentication. Browser mutations from other origins are rejected; this is not a substitute for network access controls. Client calls Discovery via `host.docker.internal:8081` using Docker's host-gateway. The previously applied ports delta is required and the host firewall must allow this connection from the Docker bridge. The client itself does not directly open RocksDB or edit Discovery files.

## One-time Google Drive authorization (Windows browser)

Enable Google Drive API for your OAuth desktop client in Google Cloud. From the `inception-client` repo root, on Windows:

```powershell
$env:INCEPTION_DATA_DIR = "$PWD\data"
New-Item -ItemType Directory -Force data\google-drive
# Copy your Google OAuth Desktop credentials JSON into data\google-drive\credentials.json.
dotnet run --project src/Inception.Client -- --authorize-drive
```

Authorize in the local browser. The official SDK creates `data/google-drive/tokens/Google.Apis.Auth.OAuth2.Responses.TokenResponse-inception`. The program requires a refresh token. Copy the complete directory to the VM as the deployment user (use your reachable SSH host):

```powershell
scp -r .\data\google-drive opc@VM_HOST:~/inception-data/
```

On the VM:

```bash
chmod -R go-rwx ~/inception-data/google-drive
```

The Linux container loads the token without starting a browser. The .NET SDK refreshes it automatically. If Google revokes it or a Testing-mode token expires, repeat authorization and redeploy/restart Client to reload credentials. Use the same OAuth client ID and full Drive scope. Protect credentials and tokens; do not put them in Git or in the web root.

Google Drive folder names are case-sensitive for this application. The target is your **My Drive** root, not a Shared Drive. `inception/input` is created when first needed; create `inception/output` and put confirmed `.json`, `.jsonl` or `.ndjson` files in it. Duplicate folder names are reported as errors instead of guessing. Google Docs are not supported as training files.

## UI

- **Workers:** list General and Vacancy workers with counters, start with/without Trace, stop, add seed URL. Worker status refreshes every ten seconds; queue statistics are not polled.
- **Statistics:** exact pending lengths and unique registered hostnames, only on explicit Refresh. Vacancy total includes career probes, displayed as a single number; totals exclude in-flight tasks; no queue contents are downloaded. Deploy Discovery with `/statistics` first.
- **Classification:** list/download/delete Vacancy trace files; move closed trace files to `inception/input` (worker ID is prefixed to the Drive filename to prevent collisions). Vacancy trace files rotate every four hours per worker. Active intervals can be downloaded as a snapshot, but must be closed before move or deletion. Local source is deleted only after Google confirms matching size and MD5 checksum. This tab also lists confirmed files in `inception/output` and imports them into Training.
- **Training:** list/download/delete actual training batch JSON files, upload labelled files, merge selected batches, display and train the active model. Uploads and Drive imports use the existing Discovery import and require every record to have a valid confirmed classification. Imported files are normalized into JSON arrays with generated batch names. Drive source goes to Trash only after successful import; if any operation fails, the source is retained where possible. Retrying an interrupted import may create another batch, but training uses the latest label per page. Deleting a batch recalculates hostname confirmations and Vacancy queue priorities from remaining batches. It does not change the active model; use Train and activate model to update it.
- **Vacancies:** paginated (25, 50 or 100 per page; default 50) list of suitable vacancies already published by Discovery in the common database. Displays title, company, location, editable status, original and application links, and contact email if available. Status filtering happens in Discovery before pagination; description is not transferred to the Client list. The list reads Discovery’s existing `/vacancies` API; it does not re-assess vacancies or invent relevance scores. If no suitable vacancies have been published, the table is empty. Refresh reloads the current page.

A transfer is limited to 128 MiB and buffered in memory. Google authentication is not needed for local worker/training/trace operations. File operations are server-side and restricted to the specified folders. Drive transfers are not cross-system transactions; if interrupted after destination write, a source and destination may temporarily coexist. Do not edit the source concurrently during a transfer.

## Data layout

```
~/inception-data/
├── discovery/trace/vacancy/
├── discovery/training/
├── discovery/model.json
├── client/settings.json
└── google-drive/credentials.json
    google-drive/tokens/
```

Client health: `http://localhost:8084/health` on VM. CI smoke tests verify the static UI, token-free management, vacancy pagination, cross-origin rejection, authenticated upstream proxy endpoints and missing-credentials handling using a mock Discovery API. Real Google Drive calls and interactive OAuth are not performed in CI.

Drive moves need no confirmation. Each clicked button shows its own spinner; several different files can be submitted without waiting for one another. The server runs up to two transfers concurrently (remaining requests wait), rejects duplicate in-flight moves of the same file and preserves the source on failure where possible. Delete and model-training confirmations remain.

### Empty or oversized training text

Confirmed records with empty or whitespace-only text are skipped during batch import; text longer than 150,000 UTF-16 code units is truncated to the classifier limit. Invalid labels and URLs still reject the batch, as do missing confirmations in strict import. The result reports `count` and `skipped`. A Google Drive source is moved to recoverable Trash only if at least one valid record was saved; an all-empty file is retained.

### Training tab
Training downloads use native browser file downloads through a streaming Client proxy; independent downloads do not acquire the UI busy flag, and the 128 MiB limit remains. Active model is shown above Training files. Select at least two batches using checkboxes, then **Merge selected**. The first selected filename remains the target; other batches are deleted only after the combined JSON array is published. Record chronology and the effective training corpus are preserved. If unselected overlapping batches would change the effective records, the merge is rejected; include those batches or select a different target. The combined selection and resulting file must fit within 128 MiB. Google Drive output remains on Classification. Merging does not retrain the active model.

### Agent vacancy API

`GET /api/vacancies?status=to%20process&limit=20` (summary, cursor `after`), `GET /api/vacancies/{id}` (full vacancy with description and applyUrl), `POST /api/vacancies/{id}/status` (`status`, optional `expectedStatus`). Use only over the trusted WireGuard network; Client intentionally has no token. No application submission endpoint is added by this change. Extension upload accepts optional `applyUrl`.


## CI code coverage

The `coverage` job runs before deployment on an isolated Linux x64 runner. It publishes a temporary .NET 10 build, instruments only the `Inception.Client` assembly using Coverlet Console, runs existing API smoke tests and applicable internal, browser and restart checks, and merges hit data (not averages of percentages). The deployment image is built and smoke-tested separately on the original target architecture. No instrumentation is installed on the VM.

The GitHub Actions job log and Summary contain actual line/branch counts and percentages. The `inception-client-coverage` artifact contains Cobertura XML, LCOV and Coverlet JSON, including per-phase results. Test source files named `*Checks.cs` are excluded from the coverage denominator, not production paths. Coverage thresholds are opt-in repository variables `COVERAGE_MIN_LINE` and `COVERAGE_MIN_BRANCH` (0–100; default 0 until the initial baseline is measured). A failed test, missing/empty coverage or configured threshold failure blocks deployment.

Local run (Linux with .NET 10 and Python 3; Discovery additionally needs `librocksdb-dev` and `libatomic1`):

```bash
bash scripts/coverage.sh Client
```

The Client coverage suite additionally requires `pip install playwright==1.57.0` and `python -m playwright install --with-deps chromium`. It exercises the real UI against the local Discovery mock. Coverlet does not measure JavaScript coverage.
