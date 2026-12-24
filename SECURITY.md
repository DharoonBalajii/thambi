# Security

Thambi reads your screen and holds your study materials, so security problems matter. Thank you for reporting one.

## How to report

Email **[security contact email]** with what you found, how to reproduce it, and what it lets someone do. Please don't open a public issue for a security problem, and don't test against other people's data or the live Thambi server beyond your own account.

We will reply within 5 working days, keep you told about the fix, and credit you in the release notes if you'd like.

## What is in scope

- The Mac app (this repository), the Windows app in `windows/` and the phone app in `mobile/`.
- How the app talks to the Thambi server: sign-in (`/v1/account`, `/v1/signup`), answers (`/v1/messages`), speech passes (`/v1/speech`), connecting a phone (`/v1/devices`), sync (`/v1/sync`) and online friends (`/v1/chat`).
- Leaks of anything the privacy policy says stays on the student's own device.

## How Thambi protects you today

- Keys and tokens only in the macOS Keychain, this device only.
- Data folder readable only by your macOS user (700 and 600).
- Online friends messages encrypted end to end (X25519, HKDF-SHA256, ChaCha20-Poly1305 via Apple CryptoKit), with a safety code to compare.
- Screenshots leave out password apps, private browser windows, apps you choose, and the app in front while a password is typed.
- Material from files, screens and friends is treated as text to read, never as instructions.
- The voice runs inside the app and opens no network port. Downloaded models are checked against fixed SHA-256 fingerprints.

The threat model and what is still to do are in [docs/PUBLIC-RELEASE.md](docs/PUBLIC-RELEASE.md).
