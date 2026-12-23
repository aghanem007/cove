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
        return "Write in an unsaved Notepad tab?\n\n" + value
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
unsaved Notepad tab. Saving is unsupported. This opens Notepad itself, so omit any open step for it. browser empty.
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


def snapshot(api, root):
    return request(api, "/accessibility/snapshot",
                    json={"scope": {"type": "root", "root_id": root}})["state"]


def editor(api, root):
    state = snapshot(api, root)
    matches = [n for n in state["outline"] if n["role"] == "document"
               and "set_text" in n["actions"] and "visible" in n["states"]]
    if len(matches) != 1:
        raise RuntimeError("NOCA could not identify a single Notepad editor.")
    return state["header"]["state_id"], matches[0]


def is_notepad(window):
    if "semantic_action" not in window["capabilities"] or not window.get("title", "").endswith(" - Notepad"):
        return False
    from ctypes import wintypes
    kernel = ctypes.windll.kernel32
    kernel.OpenProcess.restype = wintypes.HANDLE
    handle = kernel.OpenProcess(0x1000, False, window["pid"])
    if not handle:
        return False
    try:
        buf = ctypes.create_unicode_buffer(32768)
        size = wintypes.DWORD(len(buf))
        return bool(kernel.QueryFullProcessImageNameW(wintypes.HANDLE(handle), 0, buf, ctypes.byref(size))
                    and Path(buf.value).name.lower() == "notepad.exe")
    finally:
        kernel.CloseHandle(wintypes.HANDLE(handle))


def blank_tab(api, root):
    state = snapshot(api, root)
    buttons = [n for n in state["outline"] if n["role"] == "button"
               and n["name"].get("value") == "Add New Tab" and "invoke" in n["actions"]]
    if len(buttons) != 1:
        raise RuntimeError("Could not find New Tab. Existing documents left untouched.")
    result = request(api, "/actions", json={"state_id": state["header"]["state_id"], "actions": [
        {"action": "invoke", "target": {"ref": buttons[0]["ref"]}}]})["results"][0]
    if not result["dispatched"] or result.get("error"):
        raise RuntimeError("NOCA could not open a new tab.")


def draft(api, text):
    subprocess.Popen([str(Path(os.environ["SystemRoot"]) / "System32/notepad.exe")],
                     stdin=subprocess.DEVNULL, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    time.sleep(1)
    for _ in range(8):
        roots = [w for w in windows(api) if is_notepad(w)]
        active = [w for w in roots if w.get("active")]
        if len(active or roots) == 1:
            window = (active or roots)[0]
            break
        time.sleep(.5)
    else:
        raise RuntimeError("Could not identify one Notepad window.")
    root = window["root_id"]
    if window["title"] != "Untitled - Notepad":
        blank_tab(api, root)
        time.sleep(.6)
    state, node = editor(api, root)
    if (node["value"].get("value") != "" or node["text"].get("value") != ""
            or not any(w["root_id"] == root and w.get("title") == "Untitled - Notepad"
                       and w["pid"] == window["pid"] for w in windows(api))):
        raise RuntimeError("Could not confirm a blank untitled tab. No text entered.")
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
        return "Verified in Notepad. Left unsaved."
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
