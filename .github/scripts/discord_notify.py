#!/usr/bin/env python3
"""Posts pull requests into main to a Discord forum channel, one thread per PR.

Run by .github/workflows/discord.yml. It handles three GitHub events:
  pull_request         opened (creates the PR's thread), reopened, ready for review, merged or closed
  pull_request_review  approved, changes requested, or a review with a comment
  workflow_run (CI)    passed, or failed with the first error from the ci-reports artifact

Mentions: the PR's author on everything after "opened", and the watchers (repository variable
DISCORD_WATCHERS) on everything including "opened". Nobody is mentioned for their own action, and
only people whose GitHub username is in the repository variable DISCORD_USER_MAP can be mentioned.

The Discord thread's id is remembered in a comment the workflow leaves on the PR
(<!-- crucible-discord-thread:ID -->), so later events post into the same thread.
Standard library only, so the runner needs nothing installed.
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

def find_thread(number):
    page = 1
    while True:
        comments = gh(f"/issues/{number}/comments?per_page=100&page={page}")
        for c in comments:
            m = re.search(rf"<!-- {MARKER}:(\d+) -->", c.get("body") or "")
            if m:
                return m.group(1)
        if len(comments) < 100:
            return None
        page += 1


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
    gets one, starting with the "opened" message (embed=None posts only that)."""
    thread = find_thread(pr["number"])
    if thread is None:
        first = {"thread_name": f"#{pr['number']} {pr['title']}"[:100], "embeds": [opened_embed(pr)]}
        if embed is None:   # the "opened" message itself carries the ping
            first.update(ping or {})
        message = discord(first)
        thread = message["channel_id"]
        gh(f"/issues/{pr['number']}/comments", "POST", {
            "body": f"Updates for this pull request are posted in its Discord thread.\n<!-- {MARKER}:{thread} -->"})
    if embed is not None:
        discord({"embeds": [embed], **(ping or {})}, thread)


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
    n = pr["number"]
    if action == "opened":
        post(pr, None, ping_for(pr, f"new pull request #{n} from {pr['user']['login']}.", who, author=False))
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


def on_ci(payload):
    run = payload["workflow_run"]
    if not run.get("pull_requests"):
        return
    pr = gh(f"/pulls/{run['pull_requests'][0]['number']}")
    if pr["base"]["ref"] != BASE_BRANCH:
        return
    n, sha = pr["number"], run["head_sha"][:7]
    jobs = gh(f"/actions/runs/{run['id']}/jobs?per_page=50")["jobs"]

    results, snippet = [], None
    for job in sorted(jobs, key=lambda j: j["name"], reverse=True):     # VS 2026 first
        label = next((k for k in ARTIFACTS if k in job["name"]), job["name"])
        if job["conclusion"] == "success":
            results.append(f"**{label}:** ✅ passed")
            continue
        failed = next((s["name"] for s in job.get("steps", []) if s.get("conclusion") == "failure"), None)
        results.append(f"**{label}:** ❌ {failed + ' failed' if failed else job['conclusion']}")
        if snippet is None:
            snippet = error_snippet(run["id"], label, failed)

    if run["conclusion"] == "success":
        embed = simple(pr, f"✅ CI passed on #{n}", GREEN,
                       "\n".join(results) + "\nBuild, ShaderGraphTests and Cook passed on both.",
                       run["html_url"], run["updated_at"])
        embed["footer"] = {"text": f"Commit {sha} · ready for review"}
        ping = ping_for(pr, f"CI passed on #{n}. It's ready for review.")
    else:
        text = "\n".join(results)
        if snippet:
            text += "\n```\n" + clip(snippet, 900).replace("```", "'''") + "\n```"
        text += f"\n[View run summary]({run['html_url']})"
        embed = simple(pr, f"❌ CI failed on #{n}", RED, text, run["html_url"], run["updated_at"])
        embed["footer"] = {"text": f"Commit {sha}"}
        ping = ping_for(pr, f"CI failed on #{n}.")
    post(pr, embed, ping)


def main():
    if not WEBHOOK:
        # Pull requests from forks and from Dependabot get no repository secrets.
        print("DISCORD_WEBHOOK_URL is not available to this run; nothing posted.")
        return 0
    payload = json.loads(Path(os.environ["GITHUB_EVENT_PATH"]).read_text())
    handler = {"pull_request": on_pull_request, "pull_request_review": on_review, "workflow_run": on_ci}.get(EVENT)
    if handler is None:
        print(f"Event {EVENT} is not handled.")
        return 0
    handler(payload)
    return 0


if __name__ == "__main__":
    sys.exit(main())
