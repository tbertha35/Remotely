# Remotely

Self-hosted remote control and remote scripting for your own computers, plus quick support sessions for helping other people.  It's built with .NET, Blazor, and SignalR.

This is a modified version of [immense/Remotely](https://github.com/immense/Remotely), which is copyright Immense Networks. The changes in this fork began in December 2026, and are listed in the [commit history](https://github.com/tbertha35/Remotely/commits/master). Both are licensed under the [GNU GPL v3](LICENSE).

![image](.github/media/ask-remote.png)

## Quickstart

The Docker image comes from this repo's [Build workflow](#building).

```
mkdir -p /var/www/remotely
wget -q https://raw.githubusercontent.com/tbertha35/Remotely/master/docker-compose/docker-compose.yml
# The server runs as a non-root user (ID 1654), which needs to own the data folder.
sudo chown -R 1654:1654 /var/www/remotely
docker compose up -d
```

The server only listens on the Docker host itself, at port 5000.  Put a reverse proxy with HTTPS in front of it, then:

1. Open the site and click `Register`.  The first account is the admin, and nobody else can register afterward.
2. Set up an authenticator app when asked, and save the recovery codes.
3. On the Server Config page, set the public URL to the address you use to reach the site.

To change the port, edit the left side of the port mapping in `docker-compose.yml`.

## Reverse Proxies

The proxy needs to support WebSockets and send these headers: `X-Forwarded-Proto`, `X-Forwarded-Host`, and `X-Forwarded-For`.  Caddy does this by default.  There's an [example for Nginx](Utilities/Example_Nginx_Config.txt).

The headers are only accepted from the same machine and from the Docker gateway (172.28.0.1).  If your proxy has a different address, add it to `KnownProxies` on the Server Config page.  See [Microsoft's documentation](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer) for more details.

If links and installers have the wrong address, set `PublicUrl`.

## Data and Backups

Everything is saved in `/app/AppData` in the container, which is `/var/www/remotely` on the Docker host.  It has the SQLite database (`Remotely.db`), the logs, and the server's encryption keys (`DataProtectionKeys`).

Keep backups private.  The database has the scripts and device list, and the keys can decrypt the saved email password and create sign-in cookies.

## Upgrading from the Original Remotely

Back up `Remotely.db` first. The first start updates the database and permanently deletes any alerts, API keys, and pending invites.

Session recording was removed.  Old recordings aren't deleted automatically anymore, so delete the `recordings` folder if you don't need them.

## Two-Factor Authentication

Every account needs an authenticator app.  After signing in for the first time, you'll be asked to set one up before you can use the site.  Save the recovery codes that you're shown, since they're the only way in if you lose your phone.

The terminal and scripts ask for a new code each time you open or reload the site, and after 15 minutes without using them.  Scheduled scripts keep running on their own.

## Accounts

Admins of the organization can use the Organization and Branding pages, where they add users and control which devices they can access.  Server admins can also use the Server Config and Server Logs pages.

## Adding Devices

Copy a command from the Deploy page and run it on the device, or download an installer from the Downloads page.  Each command or installer contains a one-time code that works for one new device.  Codes expire after 24 hours, or when the server restarts.

If you remove a device from the list, it needs a new code to come back.  Updating or reinstalling a device doesn't need one.

- Windows: 64-bit Windows 10 or 11.
- Linux: 64-bit Ubuntu (latest LTS).  The Manjaro installer isn't tested.

## Quick Support

People can download a quick support client from the Downloads page and give you the session ID that it shows.  They don't need an account.

The server's address is stored in the file's name, so the file shouldn't be renamed.  The name and icon on the Branding page are used in the client.

On Ubuntu, the client needs these packages: `libx11-dev libxrandr-dev libc6-dev libxtst-dev xclip`.

## Scheduled Scripts

Only administrators can create schedules. A scheduled script runs with the access of the person who created the schedule. Each time it runs, the server checks that they can still use the script and access each device. Schedules are only visible to their creator and administrators.

## Controls

On a touchscreen:

- Left-click: Tap
- Right-click: Long-press, then release
- Click and drag: Long-press, then drag

In the terminal:

- `/`: Switch between shells.  The shortcuts can be changed on the User Options page.
- Up/Down: Go through previous commands.
- Tab: Complete a PowerShell command.  Ctrl + Space shows all completions.
- Ctrl + Q: Clear the output.

## Configuration

These are on the Server Config page.  Some only apply after restarting the server.

- AllowDeviceEnrollment: Whether new devices can be added.  Each one also needs a one-time code.
- BannedDevices: Device IDs, names, or IP addresses to ban.  They'll be told to uninstall when they try to connect.
- DataRetentionInDays: How long script results, shared files, and logs are kept.  Use -1 to keep them.
- EnableWindowsEventLog: Whether to also write to the Windows Event Log, if the server runs on Windows.
- EnforceAttendedAccess: Whether someone at the device has to approve remote control.
- ForceClientHTTPS: Make installers and clients use HTTPS, even if the reverse proxy's headers are missing.
- KnownProxies: Addresses of your reverse proxies, if they aren't on the same machine.
- MaxConcurrentUpdates: How many devices can download an update at once.
- MessageOfTheDay: A message to show on the home page.
- PublicUrl: The address people use to reach the server, such as `https://remote.example.com`.  It's used in emails, installers, and desktop clients.  Password reset emails won't be sent until this is set, because the address in a request can be faked.
- RedirectToHttps: Whether to redirect HTTP requests to HTTPS.
- RemoteControlNotifyUser: Whether the device shows a notification when remote control starts.
- RemoteControlRequiresAuthentication: Whether you need to be signed in to use the remote control page.
- Smtp settings: The account for sending password resets and script errors.  The password is encrypted in the database.
- Theme: The default color theme.  Each user can choose their own on the User Options page.
- TrustedCorsOrigins: Other websites whose scripts can make requests to this server.  Leave this empty unless you need it.
- UseHsts: Whether to tell browsers to only use HTTPS for this site.
- UseHttpLogging: Logs the details of each request, for finding problems with a reverse proxy.  Turn it off when you're done.

## Logs

- Server: `/var/www/remotely/logs` on the Docker host, or the Server Logs page.
- Windows devices: `%ProgramData%\Remotely\Logs`
- Linux devices: `/var/log/remotely`

## Building

The Build workflow on the Actions tab builds the clients and server, then publishes the Docker image to `ghcr.io`.

### Signed Updates

Devices update themselves from your server, but only install updates that were signed by the Build workflow and are newer than what they have.  Someone who gets into the server can't use an update to install their own software.  They could still use the server's other features, such as scripts, so the server itself still needs to be protected.

The workflow needs a private key, which you only create once:

1. Run this in Git Bash or Linux: `openssl genpkey -algorithm EC -pkeyopt ec_paramgen_curve:P-256 -out remotely-update-key.pem`
2. On GitHub, go to the repo's Settings > Secrets and variables > Actions, and add a repository secret named `UPDATE_SIGNING_KEY` with the file's contents.
3. Store the file somewhere safe, such as a password manager, then delete it.  Never put it on the server or in the repo.

If you lose or replace the key, existing devices won't accept new updates until you reinstall them from the Deploy page.  Reinstalling is also how you go back to an older version.

### Development

You need the .NET 10 SDK and Git.  The Windows clients can only be built on Windows, and `Utilities/Publish.ps1` also needs Visual Studio 2026 or its Build Tools.

- Open `Remotely.sln` in Visual Studio, or run `dotnet build Remotely.Windows.slnf`.
- A debug build of the agent uses a fixed device ID and connects to https://localhost:5001, so you can run it together with the server.
