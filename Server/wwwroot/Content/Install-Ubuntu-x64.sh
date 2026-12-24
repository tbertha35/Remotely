#!/bin/bash
HostName=
Organization=
EnrollmentCode=
GUID=$(cat /proc/sys/kernel/random/uuid)
UpdatePackagePath=""
InstallDir="/usr/local/bin/Remotely"
LogDir="/var/log/remotely"
LogPath="$LogDir/Agent_Install.log"

if [ "$(id -u)" -ne 0 ]; then
    echo "This script must be run as root (e.g. with sudo)."
    exit 1
fi

mkdir -p "$LogDir"

fail() {
    echo "$1  Aborting install." | tee -a "$LogPath"
    exit 1
}

while [ $# -gt 0 ]; do
    case "$1" in
        --uninstall)
            systemctl stop remotely-agent
            rm -r -f "$InstallDir"
            rm -f /etc/systemd/system/remotely-agent.service
            systemctl daemon-reload
            exit
            ;;
        --path)
            UpdatePackagePath="$2"
            shift
            ;;
        --organization)
            Organization="$2"
            shift
            ;;
        --server-url)
            HostName="$2"
            shift
            ;;
    esac
    shift
done

# The agent includes the .NET runtime, but not the libraries that the runtime needs.
apt-get update
apt-get -y install curl wget unzip jq xclip openssl ca-certificates libicu-dev libc6-dev libx11-dev libxrandr-dev libxtst-dev

command -v jq > /dev/null || fail "The jq package couldn't be installed."

[ -n "$HostName" ] && [ -n "$Organization" ] || fail "The server URL or organization is missing."

# mktemp creates a folder that only root can access, so other users can't swap the files.
WorkDir=$(mktemp -d) || fail "Couldn't create a temporary folder."
trap 'rm -rf "$WorkDir"' EXIT

if [ -z "$UpdatePackagePath" ]; then
    echo "Downloading client." | tee -a "$LogPath"
    wget -q -O "$WorkDir/Remotely-Linux.zip" "$HostName/Content/Remotely-Linux.zip" || fail "Client files failed to download."
else
    echo "Copying install files." | tee -a "$LogPath"
    cp "$UpdatePackagePath" "$WorkDir/Remotely-Linux.zip" || fail "Client files couldn't be copied."
    rm -f "$UpdatePackagePath"
fi

unzip -q "$WorkDir/Remotely-Linux.zip" -d "$WorkDir/files" || fail "Client files couldn't be extracted."

# Keep the existing connection info, since it has the secret that identifies this device.
ConnectionInfo="{}"
if [ -f "$InstallDir/ConnectionInfo.json" ]; then
    ConnectionInfo=$(jq -c 'objects' "$InstallDir/ConnectionInfo.json" 2> /dev/null)
    [ -n "$ConnectionInfo" ] || ConnectionInfo="{}"
fi

ConnectionInfo=$(echo "$ConnectionInfo" | jq \
    --arg id "$GUID" \
    --arg host "$HostName" \
    --arg org "$Organization" \
    --arg code "$EnrollmentCode" \
    '.DeviceID = (if (.DeviceID // "") == "" then $id else .DeviceID end)
    | .Host = $host
    | .OrganizationID = $org
    | .ServerVerificationToken = ""
    | if $code == "" then . else .EnrollmentCode = $code end') || fail "Couldn't create the connection info."

rm -r -f "$InstallDir"
rm -f /etc/systemd/system/remotely-agent.service

mkdir -p "$InstallDir"
cp -r "$WorkDir/files/." "$InstallDir/"
rm -rf "$WorkDir"
chmod +x "$InstallDir/Remotely_Agent"
chmod +x "$InstallDir/Desktop/Remotely_Desktop"

# Create the file with its permissions first, so other users can never read the secret.
install -m 600 /dev/null "$InstallDir/ConnectionInfo.json"
echo "$ConnectionInfo" > "$InstallDir/ConnectionInfo.json"

echo "Creating service." | tee -a "$LogPath"

serviceConfig="[Unit]
Description=The Remotely agent used for remote access.
StartLimitIntervalSec=0

[Service]
WorkingDirectory=$InstallDir
ExecStart=$InstallDir/Remotely_Agent
Restart=always
RestartSec=10

[Install]
WantedBy=graphical.target"

echo "$serviceConfig" > /etc/systemd/system/remotely-agent.service

systemctl daemon-reload
systemctl enable remotely-agent
echo "Install complete." | tee -a "$LogPath"
# This also ends the script when the agent is updating itself, so it has to be last.
systemctl restart remotely-agent
