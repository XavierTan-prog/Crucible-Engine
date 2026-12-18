#!/usr/bin/env python3
"""Posts pull requests into main to a Discord forum channel, one thread per PR.

Run by .github/workflows/discord.yml. It handles these GitHub events:
  pull_request_target  opened (creates the PR's thread), new commits pushed, reopened, ready for
                       review, merged or closed. pull_request_target (not pull_request) so it also
                       runs when the PR has a merge conflict. It only reads the PR through the API and
                       never runs the PR's code.
  pull_request_review  approved, changes requested, or a review with a comment
  workflow_run (CI)    on a PR: passed (ready for review only if the branch is up to date with
                       main), or failed with the first error from the ci-reports artifact.
                       On main: stable updated, or main failed and stable is holding.
  push to main         checks every open PR: warns when one now conflicts with main (ping), and
                       notes when one has fallen behind (no ping)

Mentions: the PR's author on everything after "opened", and the watchers (repository variable
DISCORD_WATCHERS) on everything including "opened". Nobody is mentioned for their own action,
except for merge-conflict warnings. Only people whose GitHub username is in the repository variable
DISCORD_USER_MAP can be mentioned.

Each PR's Discord thread and its last known state against main (clean, behind or conflict) are
kept in a comment the workflow leaves on the PR, so later events post into the same thread and a
PR isn't warned twice about the same state. Standard library only, so the runner needs nothing installed.
"""
import json
import os
import re
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request
from pathlib import Path

BASE_BRANCH = "main"
MARKER = "crucible-discord-thread"
STATE_MARKER = "crucible-discord-state"
# CI job name -> its reports artifact (see ci.yml)
ARTIFACTS = {"VS 2026": "ci-reports-windows-2025", "VS 2022": "ci-reports-windows-2022"}

BLUE, RED, GREEN, PURPLE, GRAY, AMBER = 0x378ADD, 0xE24B4A, 0x639922, 0x7F77DD, 0x888780, 0xBA7517

REPO = os.environ.get("GITHUB_REPOSITORY", "")
API = os.environ.get("GITHUB_API_URL", "https://api.github.com")
TOKEN = os.environ.get("GH_TOKEN", "")
WEBHOOK = os.environ.get("DISCORD_WEBHOOK_URL", "").strip()


def load_user_map():
    """GitHub username -> Discord user ID, from the repository variable DISCORD_USER_MAP (JSON).
    A username that isn't in it is shown without a ping."""
    raw = os.environ.get("DISCORD_USER_MAP", "").strip()
    if not raw:
        return {}
    try:
        data = json.loads(raw)
        return {str(k).lower(): str(v).strip() for k, v in data.items() if str(v).strip().isdigit()}
    except (ValueError, AttributeError):
        print("::warning::DISCORD_USER_MAP is not valid JSON, so nobody is pinged. "
              'Expected: {"GitHubName": "DiscordUserID", ...}')
        return {}


USER_MAP = load_user_map()
# GitHub usernames pinged on every PR into main (comma-separated), from the repository variable
# DISCORD_WATCHERS. They need an entry in DISCORD_USER_MAP too.
WATCHERS = [w.strip() for w in os.environ.get("DISCORD_WATCHERS", "").split(",") if w.strip()]
EVENT = os.environ.get("GITHUB_EVENT_NAME", "")


# ---------------------------------------------------------------- HTTP helpers

def http(method, url, body=None, headers=None, label=None):
    """JSON request with retries on rate limits. label hides the URL (the webhook URL is a secret)."""
    data = json.dumps(body).encode() if body is not None else None
    for _ in range(5):
        req = urllib.request.Request(url, data=data, method=method, headers=dict(headers or {}))
        if data is not None:
            req.add_header("Content-Type", "application/json")
        try:
            with urllib.request.urlopen(req, timeout=30) as resp:
                text = resp.read().decode()
                return json.loads(text) if text else None
        except urllib.error.HTTPError as e:
            detail = e.read().decode(errors="replace")
            if e.code == 429:
                try:
                    wait = float(json.loads(detail).get("retry_after", 2))
                except ValueError:
                    wait = 2.0
                time.sleep(wait + 0.5)
                continue
            where = label or url.split("?")[0]
            raise RuntimeError(f"{method} {where} failed with {e.code}: {detail[:500]}") from None
    raise RuntimeError(f"{method} {label or url} kept being rate limited")


def gh(path, method="GET", body=None):
    return http(method, f"{API}/repos/{REPO}{path}", body, {
        "Authorization": f"Bearer {TOKEN}",
        "Accept": "application/vnd.github+json",
        "X-GitHub-Api-Version": "2022-11-28",
        "User-Agent": "crucible-discord-notify",
    })


def discord(payload, thread_id=None):
    url = WEBHOOK + ("&" if "?" in WEBHOOK else "?") + "wait=true"
    if thread_id:
        url += f"&thread_id={thread_id}"
    payload.setdefault("allowed_mentions", {"parse": []})   # never ping @everyone by accident
    # Discord refuses Python's default User-Agent.
    return http("POST", url, payload,
                {"User-Agent": f"DiscordBot (https://github.com/{REPO}, 1.0)"}, label="Discord webhook")


# ---------------------------------------------------------------- the PR's thread

def find_marker(number):
    """(comment id, thread id, last state) from the PR's marker comment, or (None, None, None)."""
    page = 1
    while True:
        comments = gh(f"/issues/{number}/comments?per_page=100&page={page}")
        for c in comments:
            body = c.get("body") or ""
            m = re.search(rf"<!-- {MARKER}:(\d+) -->", body)
            if m:
                st = re.search(rf"<!-- {STATE_MARKER}:(\w+) -->", body)
                return c["id"], m.group(1), st.group(1) if st else "unknown"
        if len(comments) < 100:
            return None, None, None
        page += 1


def marker_body(thread, state):
    return (f"Updates for this pull request are posted in its Discord thread.\n"
            f"<!-- {MARKER}:{thread} -->\n<!-- {STATE_MARKER}:{state} -->")


def save_state(comment_id, thread, old, new):
    if comment_id and new != old:
        gh(f"/issues/comments/{comment_id}", "PATCH", {"body": marker_body(thread, new)})


def ping_for(pr, text, actor=None, author=True):
    """Mentions the PR's author (unless author=False) and every watcher with text. Nobody is
    pinged for their own action (actor), and anyone without an ID in USER_MAP is left out."""
    people = ([pr["user"]["login"]] if author else []) + WATCHERS
    ids = []
    for login in people:
        discord_id = USER_MAP.get(login.lower())
        if discord_id and discord_id not in ids and not (actor and actor.lower() == login.lower()):
            ids.append(discord_id)
    if not ids:
        return None
    mentions = " ".join(f"<@{i}>" for i in ids)
    return {"content": f"{mentions} {text}", "allowed_mentions": {"parse": [], "users": ids}}


def post(pr, embed=None, ping=None):
    """Posts embed into the PR's thread, with ping (from ping_for) above it. A PR with no thread yet
    gets one, starting with the "opened" message (embed=None posts only that, with the ping).
    Returns (marker comment id, thread id, last saved state)."""
    comment_id, thread, state = find_marker(pr["number"])
    if thread is None:
        first = {"thread_name": f"#{pr['number']} {pr['title']}"[:100], "embeds": [opened_embed(pr)]}
        if embed is None:
            first.update(ping or {})
        thread = discord(first)["channel_id"]
        comment = gh(f"/issues/{pr['number']}/comments", "POST", {"body": marker_body(thread, "unknown")})
        comment_id, state = comment["id"], "unknown"
    if embed is not None:
        discord({"embeds": [embed], **(ping or {})}, thread)
    return comment_id, thread, state


# ---------------------------------------------------------------- the PR against main

def main_status(pr):
    """("conflict" | "behind" | "clean", commits behind main). GitHub works out whether a PR can be
    merged in the background, so its answer may take a few seconds to appear."""
    mergeable = pr.get("mergeable")
    for _ in range(6):
        if mergeable is not None:
            break
        time.sleep(5)
        pr = gh(f"/pulls/{pr['number']}")
        mergeable = pr.get("mergeable")
    behind = gh(f"/compare/{BASE_BRANCH}...{pr['head']['sha']}?per_page=1").get("behind_by", 0)
    if mergeable is False:
        return "conflict", behind
    return ("behind" if behind else "clean"), behind


def status_line(state, behind, branch):
    if state == "conflict":
        return (f"⚠️ **Merge conflict with `{BASE_BRANCH}`.** CI can't run until `{BASE_BRANCH}` is merged into "
                f"`{branch}` and the conflicts are resolved.")
    if state == "behind":
        s = "s" if behind != 1 else ""
        return (f"⬇️ **{behind} commit{s} behind `{BASE_BRANCH}`.** Update before review: merge `{BASE_BRANCH}` "
                f"into `{branch}`, or press **Update branch** on the PR.")
    return f"✅ Up to date with `{BASE_BRANCH}`."


# ---------------------------------------------------------------- messages

def clip(text, limit):
    text = (text or "").strip()
    return text if len(text) <= limit else text[: limit - 1] + "…"


def opened_embed(pr):
    draft = " as a draft" if pr.get("draft") else ""
    return {
        "title": clip(f"#{pr['number']} {pr['title']}", 256),
        "url": pr["html_url"],
        "color": BLUE,
        "description": f"**{pr['user']['login']}** opened a pull request into `{BASE_BRANCH}`{draft}",
        "fields": [
            {"name": "Branch", "value": f"`{pr['head']['ref']}` → `{BASE_BRANCH}`", "inline": True},
            {"name": "Changes", "value": f"{pr.get('changed_files', '?')} files · +{pr.get('additions', 0)} −{pr.get('deletions', 0)}", "inline": True},
        ],
        "footer": {"text": "CI is running for VS 2026 and VS 2022…"},
        "timestamp": pr["created_at"],
    }


def simple(pr, title, color, description, url=None, timestamp=None):
    embed = {"title": clip(title, 256), "url": url or pr["html_url"], "color": color, "description": clip(description, 4000)}
    if timestamp:
        embed["timestamp"] = timestamp
    return embed


def approvers(pr):
    reviews = gh(f"/pulls/{pr['number']}/reviews?per_page=100")
    latest = {}
    for r in reviews:                      # a reviewer's latest decision counts
        if r["state"] in ("APPROVED", "CHANGES_REQUESTED", "DISMISSED"):
            latest[r["user"]["login"]] = r["state"]
    return [u for u, s in latest.items() if s == "APPROVED"]


def error_snippet(run_id, job_label, failed_step):
    """The first error the failed step left in the ci-reports artifact, or None."""
    artifact = ARTIFACTS.get(job_label)
    if not artifact or not failed_step:
        return None
    with tempfile.TemporaryDirectory() as d:
        result = subprocess.run(["gh", "run", "download", str(run_id), "-R", REPO, "-n", artifact, "-D", d],
                                capture_output=True, text=True)
        if result.returncode != 0:
            return None
        reports = Path(d) / "CIReports"

        def lines(name):
            p = reports / name
            return [l.strip() for l in p.read_text(errors="replace").splitlines() if l.strip()] if p.exists() else []

        if failed_step.startswith("Build"):
            errors = lines("build-errors.log")
            if not errors:
                return None
            e = re.sub(r"^\d+>", "", errors[0])                 # MSBuild node prefix
            e = re.sub(r"\s*\[[^\]]*\.vcxproj\]$", "", e)       # trailing [project]
            e = re.sub(r"^.*?Crucible Engine[\\/]", "", e)     # path in the repo: from the engine folder
            e = re.sub(r"^[A-Za-z]:[\\/](?:[^\\/(]*[\\/])*", "", e)   # any other path: the file name only
            return e
        if failed_step.startswith("ShaderGraphTests"):
            out = lines("ShaderGraphTests.txt")
            fails = [l for l in out if re.search(r"fail", l, re.I)]
            return "\n".join((fails or out)[-5:]) or None
        if failed_step.startswith("Cook"):
            out = [l for l in lines("cook.log")
                   if re.search(r"\berror\b|\bmissing\b|\bfailed\b|stopped", l, re.I)
                   and not re.match(r"^\d+ (Warning|Error)\(s\)", l)]
            return "\n".join(out[:3]) or None
    return None


# ---------------------------------------------------------------- events

def on_pull_request(payload):
    pr = gh(f"/pulls/{payload['pull_request']['number']}")
    action, who = payload["action"], payload["sender"]["login"]
    n, branch = pr["number"], pr["head"]["ref"]
    if action == "opened":
        comment_id, thread, old = post(pr, None, ping_for(pr, f"new pull request #{n} from {pr['user']['login']}.", who, author=False))
        state, behind = main_status(pr)
        if state == "conflict":   # CI won't run, so say so now
            post(pr, simple(pr, f"⚠️ #{n} has a merge conflict with {BASE_BRANCH}", AMBER, status_line(state, behind, branch)),
                 ping_for(pr, f"#{n} has a merge conflict with {BASE_BRANCH}, so CI can't run."))
        save_state(comment_id, thread, old, state)
    elif action == "synchronize":
        commits, total = [], None
        try:
            compared = gh(f"/compare/{payload['before']}...{payload['after']}")
            commits, total = compared.get("commits", []), compared.get("total_commits")
        except RuntimeError:
            pass   # a force push can make the old commit unreachable
        lines = [f"`{c['sha'][:7]}` {clip(c['commit']['message'].splitlines()[0], 90)}" for c in commits[-10:]]
        if total and total > 10:
            lines.insert(0, f"… and {total - 10} earlier")
        count = f"{total} new commit{'s' if total != 1 else ''}" if total else "new commits"
        state, behind = main_status(pr)
        text = f"**{who}** pushed {count} to `{branch}`\n" + "\n".join(lines) + "\n\n" + status_line(state, behind, branch)
        if state != "conflict":
            text += "\nCI is running for VS 2026 and VS 2022…"
        embed = simple(pr, f"📥 New commits on #{n}", AMBER if state == "conflict" else BLUE, text, timestamp=pr["updated_at"])
        ping = ping_for(pr, f"#{n} now has a merge conflict with {BASE_BRANCH}, so CI can't run.") if state == "conflict" else None
        comment_id, thread, old = post(pr, embed, ping)
        save_state(comment_id, thread, old, state)
    elif action == "reopened":
        post(pr, simple(pr, f"#{n} reopened", BLUE, f"Reopened by **{who}**", timestamp=pr["updated_at"]),
             ping_for(pr, f"#{n} was reopened by {who}.", who))
    elif action == "ready_for_review":
        post(pr, simple(pr, f"#{n} is ready for review", BLUE, f"**{who}** marked it ready for review", timestamp=pr["updated_at"]),
             ping_for(pr, f"#{n} is ready for review.", who))
    elif action == "closed" and pr.get("merged"):
        merged_by = (pr.get("merged_by") or {}).get("login", who)
        ok = approvers(pr)
        text = f"Merged by **{merged_by}**" + (f" · approved by {', '.join(ok)}" if ok else " · no approvals")
        post(pr, simple(pr, f"#{n} merged into {BASE_BRANCH}", PURPLE, text, timestamp=pr["merged_at"]),
             ping_for(pr, f"#{n} was merged into {BASE_BRANCH} 🎉", merged_by))
    elif action == "closed":
        post(pr, simple(pr, f"#{n} closed without merging", GRAY, f"Closed by **{who}**", timestamp=pr["closed_at"]),
             ping_for(pr, f"#{n} was closed without merging.", who))


def on_review(payload):
    pr = gh(f"/pulls/{payload['pull_request']['number']}")
    if pr["base"]["ref"] != BASE_BRANCH:
        return
    review, n = payload["review"], pr["number"]
    state, who, body = review["state"].lower(), review["user"]["login"], (review.get("body") or "").strip()
    quote = "\n\n> " + clip(body, 500).replace("\n", "\n> ") if body else ""
    if state == "approved":
        embed = simple(pr, f"✅ #{n} approved", GREEN, f"Approved by **{who}**{quote}", review["html_url"], review["submitted_at"])
        ping = ping_for(pr, f"#{n} was approved by {who}.", who)
    elif state == "changes_requested":
        embed = simple(pr, f"✏️ Changes requested on #{n}", AMBER, f"**{who}** requested changes{quote}", review["html_url"], review["submitted_at"])
        ping = ping_for(pr, f"{who} requested changes on #{n}.", who)
    elif state == "commented" and body:
        embed = simple(pr, f"💬 #{n} reviewed", GRAY, f"**{who}** left a review comment{quote}", review["html_url"], review["submitted_at"])
        ping = ping_for(pr, f"{who} left a review comment on #{n}.", who)
    else:
        return   # an empty "comment" review: the line comments are on GitHub
    post(pr, embed, ping)


def job_results(run, jobs):
    """One line per build job (VS 2026 first), and the first error of the first failed one."""
    results, snippet = [], None
    builds = [j for j in jobs if j["name"].startswith("Build & test")]
    for job in sorted(builds, key=lambda j: j["name"], reverse=True):
        label = next((k for k in ARTIFACTS if k in job["name"]), job["name"])
        if job["conclusion"] == "success":
            results.append(f"**{label}:** ✅ passed")
            continue
        failed = next((s["name"] for s in job.get("steps", []) if s.get("conclusion") == "failure"), None)
        results.append(f"**{label}:** ❌ {failed + ' failed' if failed else job['conclusion']}")
        if snippet is None:
            snippet = error_snippet(run["id"], label, failed)
    return results, snippet


def code_block(snippet):
    return "\n```\n" + clip(snippet, 900).replace("```", "'''") + "\n```"


def stable_sha():
    try:
        return gh("/branches/stable")["commit"]["sha"]
    except RuntimeError:
        return None


def on_main_ci(run):
    """CI finished on main: say whether stable moved, or warn that main is red and stable is holding.
    Posted in the thread of the PR whose merge started the run."""
    sha = run["head_sha"]
    merged = [p for p in gh(f"/commits/{sha}/pulls") if p["base"]["ref"] == BASE_BRANCH and p.get("merged_at")]
    if not merged:
        print(f"No merged pull request leads to {sha[:7]}; nothing posted.")
        return
    pr = gh(f"/pulls/{merged[0]['number']}")
    n = pr["number"]
    jobs = gh(f"/actions/runs/{run['id']}/jobs?per_page=50")["jobs"]
    promote = next((j for j in jobs if j["name"] == "Update stable"), None)

    # Was main red before this run? Then a pass means it's green again (worth a ping).
    runs = gh(f"/actions/workflows/{run['workflow_id']}/runs?branch={BASE_BRANCH}&event=push&status=completed&per_page=10")
    previous = [r for r in runs["workflow_runs"]
                if r["id"] != run["id"] and r["conclusion"] in ("success", "failure") and r["created_at"] < run["created_at"]]
    was_red = bool(previous) and previous[0]["conclusion"] == "failure"

    stable = stable_sha()
    if run["conclusion"] == "success" and promote and promote["conclusion"] == "success" and stable == sha:
        text = (f"`{BASE_BRANCH}` passed CI after #{n} was merged, so `stable` now points to `{sha[:7]}`.\n"
                f"Zip `stable` for playtests and submissions.")
        title = f"✅ {BASE_BRANCH} is green again: stable updated" if was_red else "✅ stable updated"
        embed = simple(pr, title, GREEN, text, run["html_url"], run["updated_at"])
        ping = ping_for(pr, f"{BASE_BRANCH} is green again and stable is updated to {sha[:7]}.", author=False) if was_red else None
    elif run["conclusion"] == "success":
        why = ("the Update stable job failed: is the deploy key set up?"
               if promote and promote["conclusion"] == "failure" else "it wasn't moved")
        text = (f"`{BASE_BRANCH}` passed CI after #{n} was merged, but `stable` wasn't updated ({why}). "
                f"It's still at `{(stable or 'none')[:7]}`.")
        embed = simple(pr, "⚠️ stable not updated", AMBER, text, run["html_url"], run["updated_at"])
        ping = ping_for(pr, f"stable couldn't be updated after #{n} was merged.", author=False)
    else:
        results, snippet = job_results(run, jobs)
        text = f"CI failed on `{BASE_BRANCH}` after #{n} was merged.\n" + "\n".join(results)
        if snippet:
            text += code_block(snippet)
        holding = (f"`stable` is holding at `{stable[:7]}`, the last commit that passed."
                   if stable else "There's no `stable` yet.")
        text += (f"\n\n{holding} Don't zip `{BASE_BRANCH}` for a submission until it's green again.\n"
                 f"[View run summary]({run['html_url']})")
        embed = simple(pr, f"🚨 {BASE_BRANCH} failed CI after #{n}", RED, text, run["html_url"], run["updated_at"])
        ping = ping_for(pr, f"{BASE_BRANCH} failed CI after #{n} was merged. stable is holding at the last good commit.")
    embed["footer"] = {"text": f"Commit {sha[:7]} on {BASE_BRANCH}"}
    post(pr, embed, ping)


def on_ci(payload):
    run = payload["workflow_run"]
    if run.get("event") == "push":
        return on_main_ci(run)
    if not run.get("pull_requests"):
        return
    pr = gh(f"/pulls/{run['pull_requests'][0]['number']}")
    if pr["base"]["ref"] != BASE_BRANCH:
        return
    n, sha = pr["number"], run["head_sha"][:7]
    if run["head_sha"] != pr["head"]["sha"]:
        print(f"CI run is for {sha}, but #{n} has newer commits; their own run will report.")
        return
    jobs = gh(f"/actions/runs/{run['id']}/jobs?per_page=50")["jobs"]
    results, snippet = job_results(run, jobs)

    state = None
    if run["conclusion"] == "success":
        # Ready for review only if the branch also has everything on main (main may have moved
        # while CI ran, or the PR may have been behind already).
        state, behind = main_status(pr)
        text = "\n".join(results) + "\nBuild, ShaderGraphTests and Cook passed on both."
        if state == "clean":
            embed = simple(pr, f"✅ CI passed on #{n}", GREEN, text, run["html_url"], run["updated_at"])
            embed["footer"] = {"text": f"Commit {sha} · ready for review"}
            ping = ping_for(pr, f"CI passed on #{n}. It's ready for review.")
        else:
            text += "\n\n" + status_line(state, behind, pr["head"]["ref"])
            embed = simple(pr, f"✅ CI passed on #{n}, but update with {BASE_BRANCH} first", AMBER, text,
                           run["html_url"], run["updated_at"])
            embed["footer"] = {"text": f"Commit {sha} · not ready for review yet"}
            what = f"{behind} commit{'s' if behind != 1 else ''} behind {BASE_BRANCH}" if state == "behind" \
                else f"now conflicts with {BASE_BRANCH}"
            ping = ping_for(pr, f"CI passed on #{n}, but the branch is {what}. Update it before review.")
    else:
        text = "\n".join(results)
        if snippet:
            text += code_block(snippet)
        text += f"\n[View run summary]({run['html_url']})"
        embed = simple(pr, f"❌ CI failed on #{n}", RED, text, run["html_url"], run["updated_at"])
        embed["footer"] = {"text": f"Commit {sha}"}
        ping = ping_for(pr, f"CI failed on #{n}.")
    comment_id, thread, old = post(pr, embed, ping)
    if state:
        save_state(comment_id, thread, old, state)


def on_main_push(payload):
    """Something landed on main: check every open PR into main against it. A PR that now conflicts
    gets a warning with a ping; one that has just fallen behind gets a note without a ping. A PR
    whose state hasn't changed gets nothing, so a long-lived PR isn't warned on every merge."""
    first_line = ((payload.get("head_commit") or {}).get("message") or "").splitlines()
    first_line = first_line[0] if first_line else ""
    merged = re.match(r"Merge pull request #(\d+)", first_line)
    cause = f"#{merged.group(1)} was merged into `{BASE_BRANCH}`" if merged else \
        f"`{BASE_BRANCH}` got new commits ({clip(first_line, 80)})"
    open_prs = gh(f"/pulls?state=open&base={BASE_BRANCH}&per_page=100")
    for item in open_prs:
        pr = gh(f"/pulls/{item['number']}")
        n, branch = pr["number"], pr["head"]["ref"]
        comment_id, thread, old = find_marker(n)
        state, behind = main_status(pr)
        if state == old:
            continue
        if state == "conflict":
            embed = simple(pr, f"⚠️ #{n} now has a merge conflict with {BASE_BRANCH}", AMBER,
                           f"{cause}.\n\n" + status_line(state, behind, branch))
            ping = ping_for(pr, f"#{n} now conflicts with {BASE_BRANCH} ({cause}). CI can't run until it's resolved.")
            comment_id, thread, old = post(pr, embed, ping)
        elif state == "behind" and old in ("clean", "unknown"):
            embed = simple(pr, f"⬇️ #{n} is now behind {BASE_BRANCH}", GRAY, f"{cause}.\n\n" + status_line(state, behind, branch))
            comment_id, thread, old = post(pr, embed)
        save_state(comment_id, thread, old, state)


def main():
    if not WEBHOOK:
        # Pull requests from forks and from Dependabot get no repository secrets.
        print("DISCORD_WEBHOOK_URL is not available to this run; nothing posted.")
        return 0
    payload = json.loads(Path(os.environ["GITHUB_EVENT_PATH"]).read_text())
    handler = {"pull_request_target": on_pull_request, "pull_request": on_pull_request,
               "pull_request_review": on_review, "workflow_run": on_ci, "push": on_main_push}.get(EVENT)
    if handler is None:
        print(f"Event {EVENT} is not handled.")
        return 0
    handler(payload)
    return 0


if __name__ == "__main__":
    sys.exit(main())
