# Things for production

What must be done before Thambi (Mac, Windows, and the Thambi Phone app in `mobile/`) is released to the public. Tick each item when done. Add new items as they come up.

## Thambi Cloud server (`~/VPS/thambi-proxy`)

- [ ] Raise nightly backups from 3 to 14 copies (`KEEP_DAYS=14` in the backup unit, or the default in `backup.js`).
- [ ] Copy backups off the VPS (a second machine or object storage). Right now they are only on the same disk.
- [ ] Alert when the disk passes 70% (30 GB disk; backups are full copies of the database).
- [ ] Alert per student near the 20 MB sync quota, and decide what happens at the limit.
- [ ] Clerk: switch `CLERK_ISSUER` from the development instance to a production instance. Add the phone app to `CLERK_AUTHORIZED_PARTIES` if it uses Clerk.
- [ ] Retire the old Cloudflare quick tunnel (`thambi-tunnel.service`); keep only `api.dhelix.site`.
- [ ] Review rate limits for `/v1/sync`, `/v1/devices/*` and the reminder sender under real load.
- [ ] Load test again with sync, pairing and push traffic (`load/`), and confirm memory stays under `MemoryMax=600M`.
- [ ] Review `GLOBAL_DAILY_USD` and the per-student daily allowance for public numbers.

## Firebase (notifications)

- [ ] Separate Firebase projects for development and production.
- [ ] Production service account with only the "Firebase Cloud Messaging API Admin" role, kept in `/etc/thambi-proxy/fcm.json` (root only, passed with `LoadCredential`).
- [ ] Plan for rotating that key, and note where the old one was revoked.
- [ ] Turn off Firebase Analytics and any other data collection in the phone app (only Cloud Messaging is used).

## Thambi Phone (Android)

- [ ] Release signing key made, backed up in two places, and Play App Signing turned on.
- [ ] Play Store listing: screenshots, description, content rating, target audience (students; check rules for under-18 users).
- [ ] Play Console data safety form: exam dates and documents are synced to Thambi Cloud; screenshots are sent to the AI and not kept; device token for notifications.
- [ ] Privacy policy URL that covers the phone app.
- [ ] Android 13+ notification permission flow tested on a real phone; Android 14 rules for full-screen and exact alarms checked (we use FCM, not exact alarms).
- [ ] Crash reports (Sentry) with the same scrubbing rules as the Mac (`ThambiCrashScrub`), off until the privacy policy is agreed.
- [ ] Check the release APK holds no debug hooks, test servers or keys (`google-services.json` is fine to ship; the FCM server key is not in the app).
- [ ] App size under 20 MB per ABI, cold start under 1 s on a mid-range phone.

## Thambi Phone (iOS, later)

- [ ] Apple Developer membership.
- [ ] APNs key uploaded to Firebase.
- [ ] TestFlight build, App Store privacy labels.

## Privacy and legal

- [ ] Update `leanring-buddy/Legal/PRIVACY.md`: the server now keeps exam dates and documents the student chose to sync, and a notification token per device.
- [ ] Raise `ThambiPrivacy.currentVersion` so every Mac asks again.
- [ ] Same policy text in the Windows app and the phone app.
- [ ] Decide on end-to-end encryption of synced items (key made on the device, server stores only sealed data). Optional, but worth it before public release.
- [ ] A way for a student to delete all their synced data and devices from the phone and the Mac.

## Mac and Windows

- [ ] "Send to phone" stays off by default and is explained the first time.
- [ ] Windows app gets sync later; until then say clearly that notes from Windows do not reach the phone.
