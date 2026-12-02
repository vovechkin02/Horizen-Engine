import base64
import hashlib
import hmac
import unittest
from unittest.mock import patch
from admission_issuer import encode, issue, new_deployment


class AdmissionIssuerTests(unittest.TestCase):
    def test_canonical_known_vector(self):
        key = encode(bytes(range(32)))
        with patch("admission_issuer.time.time", return_value=2000000000), patch("admission_issuer.secrets.token_bytes", return_value=bytes(range(16))):
            token = issue(key, "test-deployment-0001", "player:123", 60)
        self.assertEqual(token, "hz1.cGxheWVyOjEyMw.2000000060.AAECAwQFBgcICQoLDA0ODw." + encode(hmac.new(bytes(range(32)), b"test-deployment-0001\nhz1.cGxheWVyOjEyMw.2000000060.AAECAwQFBgcICQoLDA0ODw", hashlib.sha256).digest()))
        self.assertEqual(len(base64.urlsafe_b64decode(token.split(".")[-1] + "=")), 32)

    def test_validation_and_fresh_nonces(self):
        key, audience = new_deployment()
        self.assertNotEqual(issue(key, audience, "player"), issue(key, audience, "player"))
        for subject, ttl in [("bad subject", 60), ("player", 121), ("player", 0), ("player", True)]:
            with self.assertRaises(ValueError):
                issue(key, audience, subject, ttl)
        with self.assertRaises(ValueError):
            issue("invalid", audience, "player")
        with self.assertRaises(ValueError):
            issue(key, "short", "player")


if __name__ == "__main__":
    unittest.main()
