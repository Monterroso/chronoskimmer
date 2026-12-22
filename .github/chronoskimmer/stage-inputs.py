"""Download an issue's attachments so Claude Code can read them from a branch.

Claude Code cloud sessions can't download github.com/user-attachments URLs. This
script runs in Actions, saves the issue text and every attachment unchanged into
the folder given as the first argument, and writes manifest.json. The workflow
commits that folder to playtest-input/issue-<N>.
"""
import json
import os
import re
import sys
import urllib.parse
import urllib.request
from pathlib import Path

ALLOWED_HOSTS = {
    "github.com", "user-images.githubusercontent.com",
    "private-user-images.githubusercontent.com", "objects.githubusercontent.com",
    "github-production-user-asset-6210df.s3.amazonaws.com",
}
FILE_LIMIT = 95 * 1024 * 1024  # GitHub rejects files of 100 MiB or more.
TOTAL_LIMIT = 300 * 1024 * 1024
MAX_FILES = 20


class AttachmentRedirects(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        url = urllib.parse.urlsplit(newurl)
        if url.scheme != "https" or url.netloc not in ALLOWED_HOSTS:
            raise ValueError("Unexpected GitHub attachment redirect")
        return super().redirect_request(req, fp, code, msg, headers, newurl)


def sniff(data):
    for magic, ext in (
        (b"\x89PNG\r\n\x1a\n", "png"), (b"\xff\xd8\xff", "jpg"), (b"GIF8", "gif"),
        (b"PK\x03\x04", "zip"),
    ):
        if data.startswith(magic):
            return ext
    if data[:4] == b"RIFF" and data[8:12] == b"WEBP":
        return "webp"
    if data[4:8] == b"ftyp":
        return "mp4"
    return "bin"


out = Path(sys.argv[1])
out.mkdir(parents=True, exist_ok=True)
issue = json.loads(Path(os.environ["GITHUB_EVENT_PATH"]).read_text())["issue"]
body = issue.get("body") or ""
(out / "issue.md").write_text(f"# {issue['title']}\n\n{body}\n", encoding="utf-8")

links = list(dict.fromkeys(re.findall(
    r"https://(?:github\.com/user-attachments/(?:assets/[0-9a-fA-F-]{36}|files/\d+/[^\s)>\"']+)"
    r"|user-images\.githubusercontent\.com/[\w./-]+)(?=[\s)>\"']|$)",
    body,
)))
opener = urllib.request.build_opener(AttachmentRedirects())
saved, failed, total = [], [], 0
for number, url in enumerate(links, start=1):
    if number > MAX_FILES:
        failed.append({"url": url, "error": f"more than {MAX_FILES} attachments"})
        continue
    try:
        with opener.open(url, timeout=120) as response:
            data = response.read(FILE_LIMIT + 1)
        if len(data) > FILE_LIMIT:
            raise ValueError("attachment is larger than 95 MiB")
        if total + len(data) > TOTAL_LIMIT:
            raise ValueError("attachments exceed 300 MiB in total")
        total += len(data)
        if "/files/" in url:
            name = re.sub(r"[^\w.-]", "_", urllib.parse.unquote(url.rsplit("/", 1)[1]))
        else:
            name = f"image.{sniff(data)}"
        name = f"{number:02d}-{name.lstrip('.') or 'file'}"
        (out / name).write_bytes(data)
        saved.append({"url": url, "file": name, "bytes": len(data)})
    except (OSError, ValueError) as error:
        failed.append({"url": url, "error": str(error)})

(out / "manifest.json").write_text(json.dumps({
    "issue": issue["number"], "attachments": saved, "failed": failed,
}, indent=2) + "\n", encoding="utf-8")
print(f"Saved {len(saved)} attachment(s); {len(failed)} failed.")
