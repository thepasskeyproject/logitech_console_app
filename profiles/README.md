# Options+ profiles

Exported Options+ profiles (`.lp5`) for the MX Creative Console, so the setup can be rebuilt on a new
machine or shared. Profiles switch automatically with the foreground app. The key behavior lives in the
Console Workflows plugin, and these files only place its actions on keys and pages.

| File | App | Pages and keys |
|---|---|---|
| `Home.lp5` | Default (any app) | Home: status keys, profile jumps. See `docs/layout.md` |
| `Build.lp5` | Windows Terminal, VS Code | Build, Claude sessions, Push |
| `Write.lp5` | Word, Outlook | Write tools and preset dial |
| `Demo.lp5` | Presentation and browser | Demo keys and scrub dial |
| `Meet.lp5` | Teams | Meeting controls (built-in Options+ actions) |

None of the files exist yet. Add each one after building the profile in Options+ (see below).

## Adding or updating a profile

1. Build or update the profile in Options+ and check it on the device.
2. Export it from Options+: open the profile's menu (`⋯`) on the device's profile list and choose
   **Export**. The wording can differ between Options+ versions. Save it to `profiles/inbox/`, which is
   gitignored.
3. Run the scrub check:

   ```powershell
   tools\check-profile.ps1 profiles\inbox\Write.lp5
   ```

   It fails on:
   - user folders, email addresses and IPv4 addresses
   - key or password material
   - your GitLab host and company domain, your lab hosts and label prefixes, and your user name, all
     read from your local config at run time
   - any extra terms you put in `%USERPROFILE%\ConsoleActions\config\scrub.local.txt`, one per line

   A clean file is copied to `profiles/`. If the check fails, remove or genericize the macro, path or
   URL in Options+, export again, and re-run.
4. Before committing, run `tools\check-profile.ps1 -All`, which re-checks everything in `profiles/`.

Keep macros generic. A macro that types a hostname, path or sign-in name puts it in the export. Use
plugin actions for anything work-specific: their settings live in `*.local.json`, which never enters
an export.

## Importing on another machine

1. Install the plugin and the actions as described in the top-level README, and create your own
   `*.local.json` files.
2. In Options+, import each `.lp5` from the device's profile list (`⋯` → **Import**), or open the
   file.
3. Keys that show `not set up` or `add file` need local setup. See `docs/layout.md`.
