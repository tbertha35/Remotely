# To-Do

## Security

- [ ] Add separate permissions for the terminal, scripts, and scheduled scripts, so access to a device doesn't automatically include them.
- [ ] Ask for a fresh authenticator (TOTP) code before using the terminal, running a script, or saving a schedule.
- [ ] Sign the Windows clients. Unsigned files can be blocked by Smart App Control and trigger SmartScreen warnings.
- [ ] Have agents verify the signature of updates before installing them.

- [ ] Add a Content Security Policy, so injected scripts are blocked even if a page has a bug.
- [ ] Encrypt the SMTP password that's saved in the database.
- [ ] Update the bundled browser libraries.

## Linux

- [ ] Find and fix the errors in the Ubuntu agent and desktop client.
- [ ] Look into ARM64 builds.

## Undecided

- [ ] Rebrand this fork, or keep the branding feature.
- [ ] Keep or remove session recording.
- [ ] Keep or remove Wake-on-LAN.
