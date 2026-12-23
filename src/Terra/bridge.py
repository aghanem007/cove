"""One task per process. Only reviewed, typed actions cross the Windows boundary."""
import ctypes
import json
import os
from pathlib import Path
import re
import secrets
import subprocess
import sys
import tempfile
import time
import unicodedata
from urllib.parse import urlsplit

BROWSERS = {"firefox": "Mozilla Firefox/firefox.exe", "chrome": "Google/Chrome/Application/chrome.exe"}
APPS = {"calculator": "calc.exe", "notepad": "notepad.exe", "paint": "mspaint.exe"}
MAX_STEPS = 5


def emit(kind, text):
    print(json.dumps({"kind": kind, "text": text}), flush=True)


def review(text):
    emit("review", text)
    if sys.stdin.readline().strip() != "approve":
        raise RuntimeError("Cancelled.")


def validate(step):
    if not isinstance(step, dict) or set(step) != {"action", "value", "browser"}:
        raise ValueError("Unexpected step format.")
    action, value, browser = (step[k] for k in ("action", "value", "browser"))
    if not all(isinstance(v, str) for v in (action, value, browser)):
        raise ValueError("Invalid action fields.")
    if not value.strip() or len(value) > 1500 or any(
            unicodedata.category(c) in ("Cc", "Cf", "Cs", "Zl", "Zp") and c != "\n" for c in value):
        raise ValueError("Invalid action content.")
    if action == "visit":
        url = urlsplit(value)
        if (browser not in BROWSERS or not value.startswith("https://")
                or not re.fullmatch(r"[a-zA-Z0-9.-]+\.[a-zA-Z]{2,}", url.netloc)
                or not value.isascii() or "\\" in value or any(c.isspace() for c in value)):
            raise ValueError("Only public-format HTTPS links without credentials are supported.")
        return f"Open in {browser.title()}?\n{value}"
    if action == "open" and value in APPS:
        return f"Open {value.title()}?"
    if action == "draft" and len(value) <= 800 and "\n" not in value:
        return "Create a blank .txt in %LocalAppData%/Cove/Drafts and write in Notepad? Save edits yourself.\n\n" + value
    if action == "answer":
        return None
    raise ValueError("Unsupported action. Try a website, Calculator, Notepad, Paint or a short draft.")


def plan(goal, codex, folder):
    prompt = """Plan for a Windows assistant. Do not use tools, files or shell commands.
Return ONLY a JSON array of 1 to 5 steps. Each object has exactly three strings:
action, value, browser. Allowed actions:
- visit: value is a complete https URL, browser firefox by default or chrome if requested.
- open: value calculator, paint or notepad. browser empty.
- draft: value is the actual requested single-line text up to 800 characters for a fresh
Notepad document. This opens Notepad itself, so omit any open step for it. browser empty.
- answer: a single standalone response to questions or explanation of unsupported requests.
No account changes, submissions, file access, terminal, screen reading, or unrelated steps.
Never claim an action was performed. If part of a request is unsupported, explain instead
of partially executing it. User request as JSON follows:\n""" + json.dumps(goal)
    out = folder / "steps.json"
    proc = subprocess.run([codex, "exec", "--ephemeral", "--ignore-user-config",
        "--no-subagents", "--skip-git-repo-check", "-s", "read-only", "-o", str(out), "-"],
        input=prompt, text=True, encoding="utf-8", errors="replace", cwd=folder,
        capture_output=True, timeout=100, creationflags=subprocess.CREATE_NO_WINDOW)
    if proc.returncode:
        raise RuntimeError("Codex could not plan this request. Check sign-in, network and usage.")
    steps = json.loads(out.read_text(encoding="utf-8"))
    if not isinstance(steps, list) or not 1 <= len(steps) <= MAX_STEPS:
        raise ValueError("No valid plan returned.")
    for step in steps:
        validate(step)
        if step["action"] == "answer" and len(steps) != 1:
            raise ValueError("Mixed answer and actions. Try a shorter request.")
    return steps


def request(api, path, **kwargs):
    response = api.request("POST" if "json" in kwargs else "GET", path, **kwargs).json()
    if not response.get("ok"):
        raise RuntimeError("NOCA stopped: " + response["error"]["code"])
    return response["data"]


def windows(api):
    return request(api, "/accessibility/windows")["roots"]


def editor(api, root):
    state = request(api, "/accessibility/snapshot",
                    json={"scope": {"type": "root", "root_id": root}})["state"]
    matches = [n for n in state["outline"] if n["role"] == "document"
               and "set_text" in n["actions"] and "visible" in n["states"]]
    if len(matches) != 1:
        raise RuntimeError("NOCA could not identify a single Notepad editor.")
    return state["header"]["state_id"], matches[0]


def draft(api, text):
    folder = Path(os.environ["LOCALAPPDATA"]) / "Cove/Drafts"
    folder.mkdir(parents=True, exist_ok=True)
    path = folder / ("Terra-" + secrets.token_hex(8) + ".txt")
    path.touch(exist_ok=False)
    subprocess.Popen([str(Path(os.environ["SystemRoot"]) / "System32/notepad.exe"), str(path)],
                     stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    for _ in range(8):
        time.sleep(.5)
        roots = [w for w in windows(api) if path.stem in w.get("title", "")
                 and "Notepad" in w["title"] and "semantic_action" in w["capabilities"]]
        if len(roots) == 1:
            break
    else:
        raise RuntimeError("Could not locate the new Notepad window.")
    root = roots[0]["root_id"]
    state, node = editor(api, root)
    if (node["value"].get("value") != "" or node["text"].get("value") != ""
            or not any(w["root_id"] == root and path.stem in w.get("title", "") for w in windows(api))):
        raise RuntimeError("The editor is not confirmed empty. Stopped.")
    result = request(api, "/actions", json={"state_id": state, "actions": [
        {"action": "set_text", "target": {"ref": node["ref"]}, "text": text}]})["results"][0]
    if not result["dispatched"] or result.get("error"):
        raise RuntimeError("NOCA declined the edit.")
    time.sleep(.4)
    _, updated = editor(api, root)
    if updated["value"].get("value") != text:
        raise RuntimeError("Could not verify the text. Check Notepad before retrying.")


def execute(api, step):
    action, value = step["action"], step["value"]
    if action == "draft":
        emit("status", "Writing in Notepad…")
        draft(api, value)
        return "NOCA verified the text in Notepad. Press Ctrl+S there to save."
    if action == "visit":
        browser = step["browser"]
        binary = Path(os.environ["ProgramFiles"]) / BROWSERS[browser]
        marker = "Mozilla Firefox" if browser == "firefox" else "Google Chrome"
        args = [str(binary), "-new-tab" if browser == "firefox" else "--new-window", value]
    else:
        marker = value.title()
        args = [str(Path(os.environ["SystemRoot"]) / "System32" / APPS[value])]
    emit("status", f"Opening {marker}…")
    subprocess.Popen(args, stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    time.sleep(1.8)
    emit("status", "Checking the window with NOCA…")
    for _ in range(2):
        for w in windows(api):
            title = w.get("title", "")
            if marker.lower() in title.lower() and (w.get("active") or w.get("focused")):
                return "NOCA saw the active window: " + title[:150]
        time.sleep(.5)
    raise RuntimeError(f"Launched {marker}. NOCA could not confirm focus. Check the window.")


def main(folder):
    sys.stdin.reconfigure(encoding="utf-8")
    goal = json.loads(sys.stdin.readline())
    if not isinstance(goal, str) or not 0 < len(goal.strip()) <= 2000:
        raise ValueError("Enter a request of up to 2,000 characters.")
    config = json.loads((Path(os.environ["LOCALAPPDATA"]) / "Cove/Terra.json").read_text(encoding="utf-8-sig"))
    sys.path.insert(0, str(Path(config["noca"]) / "controllers"))
    ctypes.windll.user32.SetProcessDpiAwarenessContext(ctypes.c_void_p(-4))
    from fastapi.testclient import TestClient
    from computer_controller.main import app
    emit("pid", str(os.getpid()))
    emit("status", "Planning with Codex…")
    steps = plan(goal, config["codex"], folder)
    if steps[0]["action"] == "answer":
        emit("answer", steps[0]["value"])
        return
    token = secrets.token_hex(32)
    auth = folder / "auth"
    auth.write_text(token)
    os.environ["NOCA_SERVICE_AUTH_TOKEN_FILE"] = str(auth)
    with TestClient(app, headers={"Authorization": "Bearer " + token}) as api:
        for i, step in enumerate(steps, 1):
            review(f"Step {i} of {len(steps)}\n" + validate(step))
            emit("result", execute(api, step))


if __name__ == "__main__":
    try:
        with tempfile.TemporaryDirectory(prefix="cove-terra-") as temp:
            main(Path(temp))
    except subprocess.TimeoutExpired:
        emit("error", "Codex timed out. Try again.")
    except (ValueError, RuntimeError, FileNotFoundError, ImportError) as exc:
        emit("error", str(exc)[:350])
    except Exception as exc:
        emit("error", "Terra stopped: " + type(exc).__name__)
