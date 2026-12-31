# Override request submission: verification suites

These reproduce the defects found in the "New Override Request" submission and prove the fixes.
They use the real ASP.NET Core framework, a real PostgreSQL server and a real browser, and they
copy the real application sources (`sync_sources.py`) instead of re-implementing them.

| Suite | What it proves |
|---|---|
| `pg_schema_test.py` | On PostgreSQL: the old entity's INSERT/SELECT fail with `42703`; the new migration repairs the table, is idempotent, keeps existing rows, and 12 concurrent identical posts create exactly one row. |
| `binding_test.py` | Real MVC model binder/validator: valid post accepted; each required rule returns its message; empty file part ignored; server-only fields cannot be over-posted. |
| `render_test.py` | Real Razor engine renders `Views/Override/Request.cshtml`: single form, token, station select inside the form with `data-val-*` rules, stale-ModelState behavior. |
| `browser_e2e.py` | Chromium + jQuery Validate 1.2x + the confirmation dialog on the rendered form: invalid → messages, no popup, no request; valid → popup → Cancel sends nothing → Confirm sends exactly one multipart POST with the file. |

```bash
python3 sync_sources.py
(cd harness_binding && dotnet build -c Release && dotnet bin/Release/net10.0/harness_binding.dll &)   # :5099
(cd harness_render  && dotnet build -c Release && dotnet bin/Release/net10.0/harness_render.dll  &)   # :5098
python3 binding_test.py
python3 render_test.py            # writes rendered.html
# e2e: page = rendered.html + bootstrap/jquery/jquery-validation(-unobtrusive) from npm and ../../wwwroot/{css,js}; see browser_e2e.py
python3 mock_server.py &          # :8767 (serves form.html and records multipart posts)
python3 browser_e2e.py
REPO=../.. PGDSN="dbname=gastest user=postgres" python3 pg_schema_test.py   # needs an empty database
```
Python deps: `requests psycopg2-binary playwright`. These tools are dev-time only; the application is unchanged ASP.NET Core MVC / EF Core / PostgreSQL.
