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
- [ ] Restore one backup on another machine, as a test, and write down the steps.
- [ ] A plan for the day the AI provider or the server is down: what students see, who gets the alarm, what to do first.
- [ ] Decide whether new accounts need an invite code (`ACCOUNTS_NEED_INVITE`, off today).

## Firebase (notifications)

- [ ] Separate Firebase projects for development and production.
- [ ] Production service account with only the "Firebase Cloud Messaging API Admin" role, kept in `/etc/thambi-proxy/fcm.json` (root only, passed with `LoadCredential`).
- [ ] Plan for rotating that key, and note where the old one was revoked.
- [ ] Turn off Firebase Analytics and any other data collection in the phone app (only Cloud Messaging is used).

## Thambi Phone (Android)

- [ ] Release signing key made, backed up in two places, and Play App Signing turned on.
- [ ] Play Store listing: screenshots, description, content rating, target audience (students; check rules for under-18 users).
- [ ] Play Console data safety form. Say all of this: username and account id; questions, photos and pages sent to the AI and not kept; synced notes, documents, cards, plans, study days and exam dates; the notification token; crash reports; how often and what kind of question is asked.
- [ ] Play Console: the data deletion questions, with the address of a web page where an account can be deleted. Google asks for this page **and** a way inside the app.
- [ ] Reports of AI answers reach you, and someone reads them. Google asks for a way to report an answer inside the app.
- [ ] Privacy policy URL that covers the phone app.
- [ ] Android 13+ notification permission flow tested on a real phone; Android 14 rules for full-screen and exact alarms checked (we use FCM, not exact alarms).
- [ ] Crash reports (Sentry) with the same scrubbing rules as the Mac (`ThambiCrashScrub`), off until the privacy policy is agreed. Written; needs `--dart-define=THAMBI_CRASH_DSN=…` in the build and one test crash.
- [ ] Check the release APK holds no debug hooks, test servers or keys (`google-services.json` is fine to ship; the FCM server key is not in the app).
- [ ] App size under 20 MB per ABI, cold start under 1 s on a mid-range phone.

## Thambi Phone (iOS, later)

- [ ] Apple Developer membership.
- [ ] APNs key uploaded to Firebase.
- [ ] TestFlight build, App Store privacy labels.

## Privacy and legal

- [x] Update `leanring-buddy/Legal/PRIVACY.md`: the server now keeps exam dates and documents the student chose to sync, and a notification token per device. (Version 10.)
- [x] Raise `ThambiPrivacy.currentVersion` so every Mac asks again.
- [x] Same policy text in the Windows app and the phone app. (It still says "your Mac" in places that a Windows student reads.)
- [ ] Decide on end-to-end encryption of synced items (key made on the device, server stores only sealed data). Optional, but worth it before public release.
- [ ] A way for a student to delete all their synced data and their account from every app. Written; needs the new server running and one try with a test account from each app.
- [ ] Publisher name, address and contact filled in the policy and the terms. The security contact in `SECURITY.md` is still a placeholder.
- [ ] `Legal/TERMS.md` still describes the time when students brought their own AI key. Write it anew, with a lawyer.
- [ ] The policy and the terms on a public web page.
- [ ] India's data protection rules, whose main duties start on 13 May 2027, checked with a lawyer: the notice, consent and how to withdraw it, a contact for complaints, telling students and the Data Protection Board about a breach, how long logs are kept, and students under 18 (a parent's consent, or 18 and over only).
- [ ] A support address, and a way to report a problem from inside each app.

## Mac and Windows

- [ ] Mac: Developer ID signing, notarisation, a signed download, and a way to ship fixes.
- [ ] Windows: run and checked on a real PC (`windows-to-test.md`), and a signed installer or the Microsoft Store.
- [ ] First run on a clean account on each platform, once with VoiceOver or Narrator, and once with the keyboard only.
- [ ] Every critical and high finding of the review in `REVIEW-FINDINGS.local.md` fixed or decided.
- [ ] "Send to my phone" stays off by default and is explained the first time. Written on the Mac and on Windows; look at it once on each.
- [ ] The new server is running **before** the new apps are given out (its README, "Deploying this version").
- [ ] Everything in `windows-to-test.md` and `phone-to-test.md` ticked.
- [ ] Tell students that this version locks saved conversations with a key: going back to an older version loses them.
