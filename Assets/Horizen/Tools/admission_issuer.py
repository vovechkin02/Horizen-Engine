"""Trusted issuer integration helper. Authenticate and authorize a subject BEFORE calling issue().

No web endpoint, credential validator, or secret storage is provided. The caller owns
identity verification, protected distribution and the deployment's key lifecycle.
"""
import base64
import hashlib
import hmac
import re
import secrets
import time


def encode(value: bytes) -> str:
    return base64.urlsafe_b64encode(value).rstrip(b"=").decode("ascii")


def new_deployment() -> tuple[str, str]:
    """Return an independent 256-bit key and random audience for one server session."""
    return encode(secrets.token_bytes(32)), "deployment-" + secrets.token_hex(16)


def issue(key: str, audience: str, verified_subject: str, ttl: int = 60) -> str:
    """Mint a one-use bearer credential for an already authenticated, authorized subject."""
    if not re.fullmatch(r"[A-Za-z0-9_.:@-]{1,128}", verified_subject):
        raise ValueError("invalid subject")
    if not re.fullmatch(r"[A-Za-z0-9_.:-]{16,96}", audience):
        raise ValueError("invalid audience")
    if type(ttl) is not int or not 1 <= ttl <= 120:
        raise ValueError("invalid credential lifetime")
    if not re.fullmatch(r"[A-Za-z0-9_-]{43}", key):
        raise ValueError("invalid issuer key")
    raw = base64.urlsafe_b64decode(key + "=")
    if len(raw) != 32 or encode(raw) != key:
        raise ValueError("invalid issuer key")
    body = ".".join(("hz1", encode(verified_subject.encode("ascii")), str(int(time.time()) + ttl), encode(secrets.token_bytes(16))))
    signature = hmac.new(raw, (audience + "\n" + body).encode("ascii"), hashlib.sha256).digest()
    return body + "." + encode(signature)
