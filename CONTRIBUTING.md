# Working on Crucible Engine: branches and CI

This is how the team gets code into `main`. The automation
lives in `.github/workflows/`.

## Day to day

1. **Branch from `main`.** Keep your usual names (`Hugo-M3`, `Kwan_M3`, ...) or use one per feature.
2. **Pull `main` into your branch often**, especially before opening a PR. Scenes and prefabs
   are JSON and merge badly when they drift far apart.
3. **Open a pull request into `main`** on GitHub. Fill in the short template.
4. **CI runs automatically** on the PR (the *CI* check). It builds the whole solution in Release
   with VS 2026 and VS 2022, runs `ShaderGraphTests`, and runs the strict Cook. It takes a while,
   because Windows runners build Extern from scratch each time. Keep working; GitHub emails you
   when it finishes.
5. **Merge when CI is green** and a teammate has approved. Don't push straight to `main`.

If CI fails, open the failed check. Each run's **Summary** page shows, for VS 2026 and VS 2022
separately, which steps passed, how many build errors and warnings there were, the first errors,
the end of the ShaderGraphTests output, any Cook problems, and any models or textures that failed to
compile. For everything else, download **ci-reports-&lt;runner&gt;** from the run's *Artifacts*. It holds:

| File | What's in it |
|---|---|
| `CIReports/build.log` | The full build output |
| `CIReports/build-errors.log`, `build-warnings.log` | Only the errors, only the warnings |
| `CIReports/ShaderGraphTests.txt` | Everything the tests printed |
| `CIReports/cook.log` | The full Cook output |
| `AssetBuildReports/Models.txt`, `Textures.txt` | Models and textures that failed to compile |

Typical causes:

| Failed step | Usually means |
|---|---|
| Configure | A CMakeLists.txt error, or `GameInfo.json` is invalid |
| Build (Release) | A compile/link error. Often it only shows in Release, or only in one VS version. Shader errors also show here |
| ShaderGraphTests | A change in `Editor/src/ShaderGraph` broke a test. Run it locally: `Build/Tools/ShaderGraphTests/Release/ShaderGraphTests.exe` |
| Cook assets (strict) | A model, texture or shader graph is broken or missing its compiled file. The run summary and `cook.log` say which |

## Submissions, playtests and the `stable` branch

**Always build playtests and zip submissions from `stable`, never from `main`.**

`stable` is the newest commit of `main` that passed CI as a whole: built with VS 2026 and VS 2022,
ShaderGraphTests passed and Cook succeeded. After every merge into `main`, CI runs on the result.
If it passes, CI moves `stable` to that commit. If it fails, `stable` stays on the last good
commit, and Discord posts a 🚨 alert in the thread of the PR that broke it.

To make a submission zip: on GitHub, switch the branch dropdown to **`stable`**, then go to
**Code → Download ZIP**. The zip holds only the repo's files, with none of your local `Build/` or
`.vs/` folders. For a playtest build, `git checkout stable`, then build in Release.

Nobody pushes to `stable` by hand: a ruleset blocks everyone except CI's deploy key.

## Discord updates

Every pull request into `main` gets its own thread in the team's Discord forum channel, named after
the PR (`#42 Throwing axe logic ...`). The bot posts there:

| When | What the thread shows |
|---|---|
| PR opened | the PR, its branch and size (plus a warning if it already conflicts with `main`) |
| Commits pushed to the PR | the new commits, and whether the branch is up to date with `main`, behind it, or in conflict |
| CI finished | **passed and up to date**: ready for review; **passed but behind `main`**: update first; **failed**: the first error and a link to the run |
| Something merged into `main` | a warning on every open PR that now **conflicts**, and a note on any that has just fallen **behind** |
| Reviews | approvals, change requests and review comments |
| Merged or closed | who merged it and who approved it |

**Only start a review once the thread says "CI passed" with no warning under it.** A green CI run
on an older commit doesn't count: when a PR conflicts with `main`, CI can't run on it at all, so
the thread's warning is the only sign. To fix "behind", merge `main` into your branch (or press
**Update branch** on the PR). To fix a conflict, merge `main` into your branch locally, resolve the
conflicts, build, and push.

The PR also gets a short comment from the workflow; that comment is how it finds the PR's thread
(and remembers whether it already warned you), so leave it in place.

Set up once (repo owner and a Discord admin):

1. In Discord, create a **forum** channel (for example `#crucible-prs`). In its settings, go to
   Integrations → Webhooks → New Webhook, and copy the webhook URL.
2. On GitHub, go to Settings → Secrets and variables → Actions → New repository secret. Name it
   `DISCORD_WEBHOOK_URL` and paste the URL. Treat the URL like a password: anyone who has it can
   post to the channel.
3. Optional: to get Dependabot's PRs in Discord too, add the same secret under the **Dependabot**
   tab on that page. GitHub doesn't give Dependabot's PRs the normal Actions secrets.

### Discord mentions

The bot pings a PR's author when something happens to their PR: CI passed or failed, approved,
changes requested, review comment, reopened, merged or closed. **Watchers** are pinged on every PR into
`main`, from the moment it's opened. Nobody is pinged for their own actions. To be pinged, your GitHub
username has to be linked to your Discord user ID:

1. **Find your Discord user ID:** in Discord, turn on Settings → Advanced → **Developer Mode**, then
   right-click your name → **Copy User ID** (a long number like `412345678901234567`).
2. **Send it to the repo owner** with your GitHub username.
3. **The repo owner adds it** in GitHub: Settings → Secrets and variables → Actions → **Variables**
   tab → `DISCORD_USER_MAP` → edit. The value is JSON, GitHub username → Discord user ID:

   ```json
   {
     "XavierTan-prog": "DISCORD_ID",
     "PhanHungVu": "DISCORD_ID",
     "kwan-c": "DISCORD_ID"
   }
   ```

   Usernames can be in any letter case. Wrap the IDs in quotes, and don't put a comma after the last
   entry. Anyone who isn't listed is shown by GitHub name without a ping. If the JSON is broken,
   nobody is pinged, and the run's log shows a warning. The change applies from the next event; no
   commit is needed.

**Watchers** are set in the same place, in a second variable, `DISCORD_WATCHERS`: GitHub usernames
separated by commas, for example `XavierTan-prog` or `XavierTan-prog,kwan-c`. A watcher also needs an
entry in `DISCORD_USER_MAP`.

It's a variable rather than a file in the repo because the repo is public: a file would publish
everyone's Discord IDs.

The workflow is `.github/workflows/discord.yml`, and the script it runs is `.github/scripts/discord_notify.py`.

## Keeping CI in step with team PCs

`.github/actions/setup-crucible/action.yml` pins the **CMake** (4.3.1) and **Vulkan SDK**
(1.4.357.0) versions. When the team upgrades either one, change it there too. Dependabot
opens a PR once a month when the GitHub Actions themselves have updates.

## One-time repo setup (repo owner)

### Protect `main`

Settings → Rules → Rulesets: the two `main` rulesets ("main: reviews", "main: CI").

### Let CI update `stable`

1. **Make a deploy key.** On your PC, in a folder *outside* the repo, run:
   ```bat
   ssh-keygen -t ed25519 -C "crucible-stable" -f stable_deploy_key -N ""
   ```
   It writes `stable_deploy_key` (private) and `stable_deploy_key.pub` (public).
2. **Add the public half to the repo:** Settings → Deploy keys → **Add deploy key**. Title
   `CI: update stable`, paste the contents of `stable_deploy_key.pub`, and tick **Allow write access**.
3. **Add the private half as a secret:** Settings → Secrets and variables → Actions → New repository
   secret, named `STABLE_DEPLOY_KEY`. Paste the *whole* contents of `stable_deploy_key`, including the
   `-----BEGIN` and `-----END` lines.
4. **Delete both key files** from your PC. GitHub has what it needs.
5. **Protect `stable`:** Settings → Rules → Rulesets → New branch ruleset, named `stable`:
   - Enforcement status: **Active**
   - Bypass list: **Add bypass → Deploy keys**, set to **Always allow**
   - Target branches: Add target → Include by pattern → `stable`
   - Rules: **Restrict creations**, **Restrict updates**, **Restrict deletions**, **Block force pushes**

`stable` appears after the next merge into `main` that passes CI.
