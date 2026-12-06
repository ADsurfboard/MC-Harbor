"""Regression checks for pinned downloads; no network is used."""
from pathlib import Path
import hashlib
import importlib.util
import io
import tempfile
import unittest
from unittest.mock import patch
from urllib.error import HTTPError

spec = importlib.util.spec_from_file_location("linux_dependencies", Path(__file__).resolve().parents[1] / "tools/setup-linux-deps.py")
dependencies = importlib.util.module_from_spec(spec)
spec.loader.exec_module(dependencies)


class DownloadChecks(unittest.TestCase):
    def setUp(self):
        self.workspace = tempfile.TemporaryDirectory()
        self.addCleanup(self.workspace.cleanup)
        self.cache = patch.object(dependencies, "CACHE", Path(self.workspace.name))
        self.cache.start()
        self.addCleanup(self.cache.stop)
        self.payload = b"pinned dependency fixture"
        self.record = dict(name="fixture.tar.gz", url="https://example.invalid/fixture", size=len(self.payload), sha256=hashlib.sha256(self.payload).hexdigest())

    def test_rate_limit_is_retried_and_verified(self):
        limited = HTTPError(self.record["url"], 429, "limited", {"Retry-After": "1"}, None)
        with patch.object(dependencies.urllib.request, "urlopen", side_effect=[limited, io.BytesIO(self.payload)]) as request, patch.object(dependencies.time, "sleep") as sleep:
            result = dependencies.download(self.record)
        self.assertEqual(result.read_bytes(), self.payload)
        self.assertEqual(request.call_count, 2)
        sleep.assert_called_once_with(2)
        with patch.object(dependencies.urllib.request, "urlopen") as request:
            self.assertEqual(dependencies.download(self.record), result)
            request.assert_not_called()

    def test_corruption_is_rejected_without_cache_or_partial(self):
        with patch.object(dependencies.urllib.request, "urlopen", return_value=io.BytesIO(b"x" * len(self.payload))), self.assertRaisesRegex(ValueError, "Checksum mismatch"):
            dependencies.download(self.record)
        self.assertEqual(list(Path(self.workspace.name).iterdir()), [])

    def test_permanent_http_error_is_not_retried(self):
        missing = HTTPError(self.record["url"], 404, "missing", {}, None)
        with patch.object(dependencies.urllib.request, "urlopen", side_effect=missing) as request, patch.object(dependencies.time, "sleep") as sleep, self.assertRaises(HTTPError):
            dependencies.download(self.record)
        self.assertEqual(request.call_count, 1)
        sleep.assert_not_called()
        self.assertEqual(list(Path(self.workspace.name).iterdir()), [])

    def test_github_authentication_is_not_forwarded_to_asset_redirects(self):
        record = {**self.record, "url": "https://api.github.com/repos/example/example/releases/assets/1"}
        with patch.dict(dependencies.os.environ, {"GH_TOKEN": "fixture-token"}), patch.object(dependencies.urllib.request, "urlopen", return_value=io.BytesIO(self.payload)) as request:
            dependencies.download(record)
        outgoing = request.call_args.args[0]
        self.assertNotIn("Authorization", outgoing.headers)
        self.assertEqual(outgoing.unredirected_hdrs["Authorization"], "Bearer fixture-token")


if __name__ == "__main__":
    unittest.main()
