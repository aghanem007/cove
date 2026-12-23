import io
import json
from pathlib import Path
import unittest
from unittest.mock import Mock, patch

from src.Terra import bridge


@patch.object(bridge, "emit")
class TerraTests(unittest.TestCase):
    def test_multiline_action_passes_through(self, emit):
        api = Mock()
        api.post.return_value.json.return_value = {"ok": True, "data": {"results": []}}
        payload = {"state_id": "s", "actions": [{"action": "set_text", "target": {"ref": "@e1"},
                   "text": "a\nb" * 500}]}
        bridge.dispatch(api, "desktop", {"path": "/actions", "payload": json.dumps(payload)})
        api.post.assert_called_once_with("/actions", json=payload)

    def test_no_automatic_retry(self, emit):
        api = Mock()
        api.post.return_value.json.return_value = {"ok": False, "error": "state_stale"}
        with self.assertRaisesRegex(ValueError, "state_stale"):
            bridge.dispatch(api, "desktop", {"path": "/actions", "payload": "{}"})
        self.assertEqual(api.post.call_count, 1)

    def test_visual_observation(self, emit):
        api = Mock()
        api.get.return_value.json.return_value = {"ok": True, "data": {"state": {
            "header": {"state_id": "test"}, "image": {"media_type": "image/png", "base64": "AA=="}}}}
        result = bridge.dispatch(api, "desktop", {"path": "/screenshot/", "payload": "{}"})
        self.assertEqual(result["contentItems"][1]["imageUrl"], "data:image/png;base64,AA==")

    def test_no_fallback(self, emit):
        with patch.object(bridge, "local") as local, self.assertRaises(RuntimeError):
            bridge.managed({}, "hello")
        local.assert_not_called()

    def test_managed_lifecycle(self, emit):
        settings = {"cli": str(Path(__file__).resolve()), "sandbox": "test", "runtime": "native"}
        with (patch.object(bridge.threading, "Thread"),
              patch.object(bridge.subprocess, "run") as run):
            run.side_effect = [Mock(returncode=0, stdout=json.dumps({"data": data})) for data in
                               ({}, {"status": "succeeded"}, {"final": {"message": "Done"}})]
            bridge.managed(settings, "test")
            self.assertEqual([c.args[0][2] for c in run.call_args_list], ["start", "status", "result"])
            self.assertIn("--approve-tools", run.call_args_list[0].args[0])
            emit.assert_called_with("answer", "succeeded · Done")

    def test_managed_stop(self, emit):
        settings = {"cli": str(Path(__file__).resolve()), "sandbox": "test", "runtime": "codex"}
        with (patch.object(bridge.sys, "stdin", io.StringIO("")),
              patch.object(bridge.subprocess, "run", return_value=Mock(returncode=0)) as run):
            bridge.managed(settings, "test")
            self.assertEqual([c.args[0][2] for c in run.call_args_list], ["start", "stop"])
            self.assertNotIn("--approve-tools", run.call_args_list[0].args[0])
