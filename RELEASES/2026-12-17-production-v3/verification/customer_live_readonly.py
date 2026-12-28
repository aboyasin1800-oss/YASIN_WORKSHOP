import json
import sqlite3
import urllib.request
import urllib.error

DB_PATH = r"C:\Users\LENOVO\AppData\Local\Temp\yasin_workshop_local.db"
CUSTOMERS_URL = "https://workshop.yasin-systems.com/api/customers"
SESSION_URL = "https://workshop.yasin-systems.com/api/auth/session"

conn = sqlite3.connect("file:" + DB_PATH + "?mode=ro", uri=True)
row = conn.execute(
    "SELECT value FROM app_settings WHERE key=?",
    ("current_user",),
).fetchone()
conn.close()

if not row:
    print("SESSION_PRESENT=False STATUS=none")
    raise SystemExit(0)

try:
    payload = json.loads(row[0])
except Exception:
    payload = {}

token = str(payload.get("SessionToken") or payload.get("sessionToken") or "")
if not token:
    print("SESSION_PRESENT=False STATUS=none")
    raise SystemExit(0)

class StatusResponseProcessor(urllib.request.HTTPErrorProcessor):
    def http_response(self, request, response):
        return response

    https_response = http_response

session_request = urllib.request.Request(
    SESSION_URL,
    headers={"Authorization": "Bearer " + token, "Accept": "application/json"},
)
customers_request = urllib.request.Request(
    CUSTOMERS_URL,
    headers={"Authorization": "Bearer " + token, "Accept": "application/json"},
)

try:
    session_response = urllib.request.build_opener(StatusResponseProcessor).open(session_request, timeout=10)
    session_status = session_response.status
except urllib.error.URLError:
    session_status = "network_error"

try:
    customers_response = urllib.request.build_opener(StatusResponseProcessor).open(customers_request, timeout=10)
    body = customers_response.read()
    data = json.loads(body.decode("utf-8", "replace")) if body else None
    count = len(data) if isinstance(data, list) else "n/a"
    customers_status = str(customers_response.status) + " COUNT=" + str(count)
except urllib.error.URLError:
    customers_status = "network_error COUNT=n/a"

print("SESSION_PRESENT=True SESSION_STATUS=" + str(session_status) + " CUSTOMERS_STATUS=" + customers_status)
