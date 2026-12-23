import unittest
from unittest.mock import Mock, patch

from src.Terra import bridge


class TerraTests(unittest.TestCase):
    def test_notepad_gets_no_filename_or_save_command(self):
        window = dict(root_id="r", title="Untitled - Notepad", pid=1, active=True)
        empty = {"ref": "@e2", "value": {"value": ""}, "text": {"value": ""}}
        with (patch.object(bridge.subprocess, "Popen") as launch,
              patch.object(bridge.time, "sleep"),
              patch.object(bridge, "is_notepad", return_value=True),
              patch.object(bridge, "windows", return_value=[window]),
              patch.object(bridge, "editor", side_effect=[
                  ("s", empty), ("next", {"value": {"value": "Hello"}})]),
              patch.object(bridge, "request", return_value={"results": [{"dispatched": True}]}) as send,
              patch.object(bridge.Path, "touch", side_effect=AssertionError)):
            bridge.draft(None, "Hello")
            self.assertEqual(len(launch.call_args.args[0]), 1)
            send.assert_called_once_with(None, "/actions", json={"state_id": "s", "actions": [
                {"action": "set_text", "target": {"ref": "@e2"}, "text": "Hello"}]})

    def test_restored_document_without_new_tab_stops(self):
        window = dict(root_id="r", title="Notes.txt - Notepad", pid=1)
        with (patch.object(bridge.subprocess, "Popen"),
              patch.object(bridge.time, "sleep"),
              patch.object(bridge, "is_notepad", return_value=True),
              patch.object(bridge, "windows", return_value=[window]),
              patch.object(bridge, "snapshot", return_value={"outline": []}),
              patch.object(bridge, "request") as send):
            with self.assertRaisesRegex(RuntimeError, "New Tab"):
                bridge.draft(None, "Hello")
            send.assert_not_called()

    def test_reviews_show_exact_content(self):
        for action, value, browser in [
            ("visit", "https://example.org/path?q=a", "firefox"),
            ("draft", "Hello from Cove", ""),
        ]:
            self.assertTrue(bridge.validate(dict(action=action, value=value, browser=browser)).endswith(value))

    def test_rejects_unsupported_input(self):
        for action, value, browser in [
            ("visit", "file:///help", "chrome"),
            ("visit", "https://example.org@other.com", "chrome"),
            ("visit", "https://example.org", "cmd"),
            ("open", "powershell", ""),
            ("draft", "one\ntwo", ""),
            ("draft", "a" * 801, ""),
            ("draft", "abc\u202edef", ""),
        ]:
            with self.subTest(value=value), self.assertRaises(ValueError):
                bridge.validate(dict(action=action, value=value, browser=browser))

    def test_cancel_before_action(self):
        with patch.object(bridge, "emit"), patch.object(bridge.sys, "stdin") as stream:
            stream.readline.return_value = "stop\n"
            with self.assertRaises(RuntimeError):
                bridge.review("Open Notepad?")

    def test_editor_must_be_unambiguous(self):
        doc = dict(role="document", actions=["set_text"], states=["visible"])
        for outline in [[], [doc, doc], [dict(doc, role="titlebar")]]:
            with patch.object(bridge, "request", return_value={"state": {"outline": outline}}):
                with self.assertRaises(RuntimeError):
                    bridge.editor(Mock(), "root")
