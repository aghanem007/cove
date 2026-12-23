import unittest
from unittest.mock import Mock, patch

from src.Terra import bridge


class TerraTests(unittest.TestCase):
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
