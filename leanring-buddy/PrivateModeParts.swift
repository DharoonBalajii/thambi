//
//  PrivateModeParts.swift
//  leanring-buddy
//
//  What private mode really closes in the app: each part names its own setting and the store that
//  owns it. Turning a part on or off here is the same as the student doing it, so the settings,
//  the stores and every switch agree.
//

import Foundation

extension PrivateModeControl {

    /// At launch, before anything that could send starts.
    func start(companionManager: CompanionManager) {
        start([
            .cloudHearing: Part(
                isOpen: { !ThambiSettings.questionSpeechOnDevice },
                setOpen: { open in
                    guard ThambiSettings.questionSpeechOnDevice == open else { return }
                    companionManager.setQuestionSpeechOnDevice(!open)
                }
            ),
            .cloudTidying: Part(
                isOpen: { ThambiSettings.dictationCleanup == .ai },
                setOpen: { open in
                    guard (ThambiSettings.dictationCleanup == .ai) != open else { return }
                    companionManager.setDictationCleanup(open ? .ai : .onThisMac)
                }
            ),
            .crashReports: Part(
                isOpen: { ThambiCrashReports.isEnabled },
                setOpen: { open in
                    guard ThambiCrashReports.isEnabled != open else { return }
                    ThambiCrashReports.isEnabled = open
                }
            ),
            .onlineFriends: Part(
                isOpen: { UserDefaults.standard.bool(forKey: NetworkSettings.onlineFriendsKey) },
                setOpen: { open in
                    // Asked first, so a store that is not needed is not made just to be told "off".
                    guard UserDefaults.standard.bool(forKey: NetworkSettings.onlineFriendsKey) != open else { return }
                    if open { OnlineChatStore.shared.turnOn(name: OnlineChatStore.shared.name) } else { OnlineChatStore.shared.turnOff() }
                }
            ),
            .wifiFriends: Part(
                isOpen: { UserDefaults.standard.bool(forKey: NetworkSettings.wifiFriendsKey) },
                setOpen: { open in
                    guard UserDefaults.standard.bool(forKey: NetworkSettings.wifiFriendsKey) != open else { return }
                    StudySocialStore.shared.setEnabled(open)
                }
            ),
            .phoneSync: Part(
                isOpen: { UserDefaults.standard.bool(forKey: NetworkSettings.phoneSyncKey) },
                setOpen: { UserDefaults.standard.set($0, forKey: NetworkSettings.phoneSyncKey) }
            ),
            // "Thambi can see my screen". Closed until the student turns it on, even if it was off
            // for an hour only; open again only because the student switched private mode off with
            // its own switch, never by opening something else (PrivateMode.reopened).
            .screenEye: Part(
                isOpen: { !ScreenEyeControl.shared.isClosed },
                setOpen: { open in
                    if open { ScreenEyeControl.shared.studentTurnedOn() } else { ScreenEyeControl.shared.studentTurnedOff(forAnHour: false) }
                }
            ),
        ])
    }
}
