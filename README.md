# Usage Quota for Jellyfin

Daily per-user data limits for each library. Built for Jellyfin 12.4.

## What it does

- Limits each user to **33.5 GB a day from `library-01`** and **50 GB a day from `library-02`** (editable).
- Counts video, audio, subtitles, downloads and artwork, both at home and remote.
- Resets at **midnight, server time**.
- Going over never cuts off a title already playing or downloading. New ones are refused.
- Shows a pop-up in the web client on every refresh while a user is over a limit.
- Admins can set custom or unlimited limits per user, lift a limit for today, or reset usage.

## Publish it (once)

1. Create a **public** GitHub repository with a `main` branch and upload these files, including `.github`.

   ```
   git init -b main
   git add .
   git commit -m "Usage Quota"
   git remote add origin https://github.com/YOUR_NAME/YOUR_REPO.git
   git push -u origin main
   git tag v1.0.0
   git push origin v1.0.0
   ```

2. Open the **Actions** tab and wait for **Release** to turn green.

## Install

1. In Jellyfin, open the Dashboard, then the plugin repositories, and add:
   `https://raw.githubusercontent.com/YOUR_NAME/YOUR_REPO/main/manifest.json`
2. Install **Usage Quota** from the plugin catalog and restart Jellyfin.
3. Open **Usage Quota** in the dashboard menu and check the library names match yours.

## Behind a reverse proxy

Add the proxy's address under Dashboard → Networking → Known proxies. Without this, every user
appears to come from the same address and some requests may be counted against the wrong person.

## Check it on your server

Set a test user's limit to 0.05 GB, then confirm with each app your users have:

- [ ] Used data rises while playing (direct play and a transcode).
- [ ] The playing title finishes and the next one is refused.
- [ ] The pop-up appears after refreshing the web client.
- [ ] A download is counted.
- [ ] The log has no "Could not tell which user requested" warnings.

## Limits of this plugin

- Native apps (such as Swiftfin or Infuse) do not show the web pop-up. They are still counted and blocked.
- Some video requests arrive without a login. The plugin matches them to a user from earlier
  requests. Two users on one home connection could occasionally be mixed up, mostly for artwork.
- Live TV and files read outside Jellyfin (for example over SMB) are not counted.
- Renaming a library means updating its name on the settings page.
- A server restart ends the "finish what you started" allowance for titles in progress.

## Releasing an update

Commit your change, then push a higher tag (`v1.0.1`). After a Jellyfin upgrade, change
`JELLYFIN_VERSION` in `.github/workflows/release.yml` first.

## Where things are

| File (under `src/Jellyfin.Plugin.UsageQuota`) | Purpose |
| --- | --- |
| `Core/QuotaService.cs` | The limit rules |
| `Core/UsageStore.cs` | Today's numbers and the midnight reset |
| `Server/QuotaFilter.cs` | Counting and blocking |
| `Server/RequestIdentifier.cs` | Working out which user is asking |
| `Server/WebNoticeInjector.cs`, `Web/quota-notice.js` | The pop-up |
| `Configuration/` | Settings and the admin page |
