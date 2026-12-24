#!/bin/bash
# Runs the real Ubuntu installer against a fake server.  Only use this on a throwaway
# machine, since it installs packages and writes to /usr/local/bin/Remotely.
set -euo pipefail

root=$(cd "$(dirname "$0")/../.." && pwd)
work=$(mktemp -d)
info=/usr/local/bin/Remotely/ConnectionInfo.json
org=11111111-1111-1111-1111-111111111111

mkdir -p "$work/bin" "$work/files/Desktop"
echo agent > "$work/files/Remotely_Agent"
echo desktop > "$work/files/Desktop/Remotely_Desktop"
printf '#!/bin/bash\necho "$@" >> "%s/systemctl.log"\n' "$work" > "$work/bin/systemctl"
chmod +x "$work/bin/systemctl"
(cd "$work/files" && python3 -m zipfile -c "$work/Remotely-Linux.zip" Remotely_Agent Desktop)

cat > "$work/server.py" <<'PY'
import http.server, sys
data = open(sys.argv[1], "rb").read()
class Handler(http.server.BaseHTTPRequestHandler):
    def do_HEAD(self):
        self.send_response(200)
        self.send_header("Content-Length", str(len(data)))
        self.end_headers()
    def do_GET(self):
        self.do_HEAD()
        self.wfile.write(data)
http.server.HTTPServer(("127.0.0.1", 5999), Handler).serve_forever()
PY
python3 "$work/server.py" "$work/Remotely-Linux.zip" 2> /dev/null &
trap 'kill %1' EXIT
sleep 1

run() {
    sed -e 's|^HostName=$|HostName="http://127.0.0.1:5999"|' \
        -e "s|^Organization=\$|Organization=\"$org\"|" \
        -e "s|^EnrollmentCode=\$|EnrollmentCode=\"$1\"|" \
        "$root/Server/wwwroot/Content/Install-Ubuntu-x64.sh" > "$work/install.sh"
    shift
    sudo env "PATH=$work/bin:$PATH" bash "$work/install.sh" "$@"
}
check() {
    actual=$(sudo jq -r "$1" "$info")
    [ "$actual" = "$2" ] || { echo "::error::$1 was '$actual' instead of '$2'"; exit 1; }
}

echo "New install"
run code1
check .OrganizationID "$org"
check .Host http://127.0.0.1:5999
check .EnrollmentCode code1
check '.DeviceID | length' 36
id=$(sudo jq -r .DeviceID "$info")
[ "$(sudo stat -c %a "$info")" = 600 ] || { echo "::error::Other users can read $info"; exit 1; }
[ -x /usr/local/bin/Remotely/Remotely_Agent ]
[ -x /usr/local/bin/Remotely/Desktop/Remotely_Desktop ]

echo "Update keeps the device's ID and secret"
sudo jq '.DeviceSecret = "secret" | del(.EnrollmentCode)' "$info" > "$work/info.json"
sudo cp "$work/info.json" "$info"
cp "$work/Remotely-Linux.zip" "$work/update.zip"
# The agent runs the copy from the update, which doesn't have the server's values filled in.
sudo env "PATH=$work/bin:$PATH" bash "$root/Server/wwwroot/Content/Install-Ubuntu-x64.sh" \
    --path "$work/update.zip" --organization "$org" --server-url http://127.0.0.1:5999
check .Host http://127.0.0.1:5999
check .OrganizationID "$org"
check .DeviceID "$id"
check .DeviceSecret secret
check .EnrollmentCode null
grep -q "restart remotely-agent" "$work/systemctl.log"

echo "Uninstall"
run "" --uninstall
[ ! -e /usr/local/bin/Remotely ]
echo "All installer checks passed."
