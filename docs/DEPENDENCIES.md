# What is inside the apps

Written by `scripts/list-dependencies.py` from the files that pin each version. Don't edit it by hand:
change the version where it is pinned, then run the script again.

The voices and speech models are not packages. The apps download them when they are first needed, and
their addresses and checksums are in `leanring-buddy/PocketVoice.swift` and
`windows/src/Thambi.Services/Speech/LocalModels.cs`.

Not listed, because no file here pins it: what the Windows packages bring along, until the first build
on a Windows PC has written a `packages.lock.json` for each project, and what Android's and Apple's
build tools fetch for the packages of the phone app.

## Mac app

| Name | Version | Where | Checksum |
|---|---|---|---|
| clerk-ios | 1.8.0 | Mac app | git commit 5cf3120d114ba33383a3c98cb56c62da8f109520 |
| Nuke | 13.2.3 | Mac app, brought by another package | git commit 9e37a277bdb527bf3ae71156ded1423f495f5168 |
| PhoneNumberKit | 5.0.16 | Mac app, brought by another package | git commit 77bee85ba05da94379b8863e78720a2e61472307 |
| sentry | 9.36.1 | Mac app, fetched by scripts/fetch-sentry.sh | SHA-256 of the archive feb1eb5c335015ad2011c9ea83ef5a9efb53ed2e6b2fcc02170005d9b2cec1ac |
| sherpa-onnx | 2.0.3 | Mac app, fetched by scripts/fetch-sherpa-onnx.sh | SHA-256 of the archive 632ea83f617d9995f01a889cc61f19579e64b0964f67e84a3526a94a049d0c70<br>SHA-256 of the header 1f738de63a206328253ff471edda96b011fa1bd6f2a028f82967a7761abc2edd |

## Windows app

| Name | Version | Where | Checksum |
|---|---|---|---|
| Microsoft.NET.Test.Sdk | 18.11.1 | Thambi.Core.Tests, Thambi.Services.Tests | none here |
| Microsoft.Windows.SDK.BuildTools | 10.0.26100.9169 | Thambi.App | none here |
| Microsoft.WindowsAppSDK | 1.8.260921001 | Thambi.App | none here |
| NAudio.Wasapi | 2.2.1 | Thambi.Platform.Windows | none here |
| org.k2fsa.sherpa.onnx.runtime.osx-arm64 | 2.0.3 | Thambi.Services.Tests | none here |
| org.k2fsa.sherpa.onnx.runtime.win-x64 | 2.0.3 | Thambi.App | none here |
| PdfPig | 0.1.16 | Thambi.Services | none here |
| QRCoder | 1.6.0 | Thambi.Services | none here |
| Sentry | 7.1.0 | Thambi.Services | none here |
| SkiaSharp | 3.119.4 | Thambi.Services | none here |
| SkiaSharp.NativeAssets.Linux | 3.119.4 | Thambi.Services.Tests | none here |
| xunit | 2.9.3 | Thambi.Core.Tests, Thambi.Services.Tests | none here |
| xunit.runner.visualstudio | 3.1.5 | Thambi.Core.Tests, Thambi.Services.Tests | none here |

## Phone app

| Name | Version | Where | Checksum |
|---|---|---|---|
| _flutterfire_internals | 1.4.0 | brought by another package | SHA-256 8e61ea4a9d2cbbc7de085f660b11ccb2c65f38417bb3f313cfdcf9b62b7e53a3 |
| archive | 4.7.1 | phone app | SHA-256 2fda90592c0afd219c5e285618a98da835cd10df38372666093d25dfe457a2d0 |
| args | 2.7.0 | brought by another package | SHA-256 d0481093c50b1da8910eb0bb301626d4d8eb7284aa739614d2b394ee09e3ea04 |
| async | 2.13.1 | brought by another package | SHA-256 e2eb0491ba5ddb6177742d2da23904574082139b07c1e33b8503b9f46f3e1a37 |
| barcode | 2.2.9 | brought by another package | SHA-256 7b6729c37e3b7f34233e2318d866e8c48ddb46c1f7ad01ff7bb2a8de1da2b9f4 |
| bidi | 2.0.13 | brought by another package | SHA-256 77f475165e94b261745cf1032c751e2032b8ed92ccb2bf5716036db79320637d |
| boolean_selector | 2.1.2 | brought by another package | SHA-256 8aab1771e1243a5063b8b0ff68042d67334e3feab9e95b9490f9a6ebf73b42ea |
| characters | 1.4.1 | brought by another package | SHA-256 faf38497bda5ead2a8c7615f4f7939df04333478bf32e4173fcb06d428b5716b |
| clock | 1.1.3 | brought by another package | SHA-256 e51d50bca3217c9a9fa2b41a30e4a38971133f5f9ec7a3d57bae095007f1d28e |
| code_assets | 1.2.1 | brought by another package | SHA-256 bf394f466ba9205f1812a0433b392d6af280f155f56651eda7c18cc32ed493b8 |
| collection | 1.19.1 | brought by another package | SHA-256 2f5709ae4d3d59dd8f7cd309b4e023046b57d8a6c82130785d2b0e5868084e76 |
| cross_file | 0.3.5+5 | brought by another package | SHA-256 f141ea4f277af142a0356955707f6556f37b03947d39d55585981a06ca437bd6 |
| crypto | 3.0.8 | phone app | SHA-256 e3626ae6270383c9e3a549f34c9e4cd26c09ae6a9adaab2bf4737a00340efdc4 |
| cupertino_ui | 1.1.8 | brought by another package | SHA-256 97e193a476a8aae209594f9378dfffe4912ab9a4fe9616a8caacdcb788a8133f |
| dbus | 0.8.1 | brought by another package | SHA-256 fe6b46eae35441227e9e750656d06a4f40c230fe96e4390da7d7ebc69a60f0b3 |
| equatable | 3.0.0 | brought by another package | SHA-256 ea36e500cbf0ec18361deabca755434f73e42fe53c5130021c7e2d6b5ebe1702 |
| fake_async | 1.3.3 | brought by another package | SHA-256 5368f224a74523e8d2e7399ea1638b37aecfca824a3cc4dfdf77bf1fa905ac44 |
| ffi | 2.2.0 | brought by another package | SHA-256 6d7fd89431262d8f3125e81b50d3847a091d846eafcd4fdb88dd06f36d705a45 |
| ffi_leak_tracker | 0.1.2 | brought by another package | SHA-256 4093d4ef9ca06ffe2786e73bfb25e22aa92112b9bb4ec941f11e3e6b61489a97 |
| file | 7.0.1 | brought by another package | SHA-256 a3b4f84adafef897088c160faf7dfffb7696046cb13ae90b508c2cbc95d3b8d4 |
| file_selector_linux | 0.9.4+1 | brought by another package | SHA-256 da76400e7872ce7637ffdce12749ec24169c25f6195c28372208e65a24bcd2ab |
| file_selector_macos | 0.9.5+2 | brought by another package | SHA-256 d785431f1910aac8a50e5c492cae912320158030a88703c67b9ef7f1f96fd7ba |
| file_selector_platform_interface | 2.7.0 | brought by another package | SHA-256 35e0bd61ebcdb91a3505813b055b09b79dfdc7d0aee9c09a7ba59ae4bb13dc85 |
| file_selector_windows | 0.9.3+6 | brought by another package | SHA-256 fbefc5fb92c6d3cbe8d284a2cd971b593bb07d2cd6da8557b81a862250b4acec |
| firebase_core | 5.2.0 | phone app | SHA-256 1a3a65a71c5a21311a37f3e94fd4aef4c77801a66008a1859b30eb1a8fc1744b |
| firebase_core_platform_interface | 8.2.0 | brought by another package | SHA-256 cc7da0faa34a02bbaa94d221810c7d0a6296c7c9ddd3a7cd2845c8352a00a5cc |
| firebase_core_web | 4.2.0 | brought by another package | SHA-256 a07d6f21a17472ac34e1013c0ad256eeeabc6efb420ac4ee9871d3cf082cf67c |
| firebase_messaging | 17.1.0 | phone app | SHA-256 b971abf6ca94426d4cfc7685d6f97a34d3e1c2fda8e21d0e923d61736a984774 |
| firebase_messaging_platform_interface | 4.12.0 | brought by another package | SHA-256 d51e4d1d1b3f575b83d3eff908f567311792601caafb04e63aff2c6ba09b6079 |
| firebase_messaging_web | 4.4.0 | brought by another package | SHA-256 d519ccbf71ca759c4817ee2894960f7bfeb6568d8adef9ec8dbc4bea848b9e74 |
| fixnum | 1.1.1 | brought by another package | SHA-256 b6dc7065e46c974bc7c5f143080a6764ec7a4be6da1285ececdc37be96de53be |
| Flutter | 3.47.9 | the checks on GitHub | SHA-256 of the archive for Linux 25ed8c3c29d51a7353f2a944310b478af8214920639524b19c50a19e6c044c5a |
| flutter | the one in Flutter | phone app | none here |
| flutter_lints | 6.0.0 | tests of the phone app | SHA-256 3105dc8492f6183fb076ccf1f351ac3d60564bff92e20bfc4af9cc1651f4e7e1 |
| flutter_local_notifications | 23.0.4 | phone app | SHA-256 2b7579556c117b535ef83835798a7f3c4003dc892a888a4a99f2107bca7b6675 |
| flutter_local_notifications_linux | 9.0.0 | brought by another package | SHA-256 bcbcf3c15e33b6866805092308f5f6ef27e1191874f6a92ef59213a0812a79a2 |
| flutter_local_notifications_platform_interface | 13.0.0 | brought by another package | SHA-256 4a49db4ce3d633ebc85c85b5fa959572600ec10bd097419c454579444308a0a0 |
| flutter_local_notifications_web | 2.0.0 | brought by another package | SHA-256 ef117694fbfcd82308ab0e324cfc9282fa50c192e24ec54a58173ae327ebc544 |
| flutter_local_notifications_windows | 4.0.1 | brought by another package | SHA-256 8e80ac29433c71e267493b397457e3a8430c5c1d9c76bb58a6971c016cdba3d7 |
| flutter_localizations | the one in Flutter | brought by another package | none here |
| flutter_plugin_android_lifecycle | 2.0.35 | brought by another package | SHA-256 3854fe5e3bff0b113c658f260b90c95dea17c92db0f2addeac2e343dd9969785 |
| flutter_riverpod | 3.5.0 | phone app | SHA-256 2ae1a93a868ae5f2d5358f521a4bfae0da7a3bfe77a60515ab5c28953b50557f |
| flutter_secure_storage | 11.2.0 | phone app | SHA-256 d4e1fb6b2cb524868929e78dc0282fa000554b22060fb53789dc481c9fc95bb8 |
| flutter_secure_storage_darwin | 0.4.3 | brought by another package | SHA-256 a031ceac9b070e62ef183cd7f7d1a8798ebde402d5049f0fe6eb3a51bd797a21 |
| flutter_secure_storage_linux | 3.0.3 | brought by another package | SHA-256 caa75bd78f017422912e3a904933113b2428eb79f981ac37acd2dd2a700458ea |
| flutter_secure_storage_platform_interface | 2.1.1 | brought by another package | SHA-256 64951127f001f546891c86f414972bf49ef2c4c8a4c92c65f5790cc0c9100045 |
| flutter_secure_storage_web | 2.1.1 | brought by another package | SHA-256 073a62b3aeb866ab4ce795f960413948e51e5a42a9b0c8333b6daf5bb3208a1c |
| flutter_secure_storage_windows | 4.2.2 | brought by another package | SHA-256 471951813a97006d899db4948acc654a4f28c440083ea08178935ce20b173ec1 |
| flutter_test | the one in Flutter | tests of the phone app | none here |
| flutter_timezone | 5.1.1 | phone app | SHA-256 7830bc64bef0b003468fc1f58fc3f3faf54817f8cd6e68fa818b306560410d68 |
| flutter_web_plugins | the one in Flutter | brought by another package | none here |
| glob | 2.2.0 | brought by another package | SHA-256 218aeb56050c714f62a3182775320dfa04602b55074873e24e31bbd39bda96fb |
| go_router | 18.2.0 | phone app | SHA-256 b86ef3b76bdc2d22b8080d8e09218d22f636150b55eacf45dd203a94113b190a |
| hooks | 2.2.0 | brought by another package | SHA-256 eaac480a35ec0814146c2c48d96aaa829e0e44a7662c88ae84c9edf4bc35651f |
| http | 1.6.0 | phone app | SHA-256 87721a4a50b19c7f1d49001e51409bddc46303966ce89a65af4f4e6004896412 |
| http_parser | 4.1.2 | brought by another package | SHA-256 178d74305e7866013777bab2c3d8726205dc5a4dd935297175b19a23a2e66571 |
| image | 4.13.1 | phone app | SHA-256 bc13f61f0f5cb77936e78ae5dae3800f442718dac5d2bc4654f03c239230ed0c |
| image_picker | 1.2.4 | phone app | SHA-256 e71b1bd9e40124041128d60fc3034c7b1598e1bba4e570bba0c70301c817013a |
| image_picker_android | 0.8.13+25 | brought by another package | SHA-256 8a7823d5d3e884f7780829d85d92110d072bdcd9ed48e2be158d2abe91a912d4 |
| image_picker_for_web | 3.1.1 | brought by another package | SHA-256 66257a3191ab360d23a55c8241c91a6e329d31e94efa7be9cf7a212e65850214 |
| image_picker_ios | 0.8.13+16 | brought by another package | SHA-256 a4aeafbe049ad99882059f186862de6fd5296c708c5805277f6f684165268af1 |
| image_picker_linux | 0.2.2 | brought by another package | SHA-256 1f81c5f2046b9ab724f85523e4af65be1d47b038160a8c8deed909762c308ed4 |
| image_picker_macos | 0.2.2+1 | brought by another package | SHA-256 86f0f15a309de7e1a552c12df9ce5b59fe927e71385329355aec4776c6a8ec91 |
| image_picker_platform_interface | 2.11.2 | tests of the phone app | SHA-256 2dee4b4e3be429db71472c9c559c981498070a61af1ba82e0e4986fc5dadc042 |
| image_picker_windows | 0.2.2 | brought by another package | SHA-256 d248c86554a72b5495a31c56f060cf73a41c7ff541689327b1a7dbccc33adfae |
| intl | 0.20.3 | phone app | SHA-256 1ca20c894b1717686a2319b8548763d812bc0aabdac580420a44c5178c57a867 |
| jni | 1.2.1 | brought by another package | SHA-256 19764f78f6b9e0d40f6395b04649d1046eb57f5ccf05afce50cc63e5a82777b0 |
| jni_flutter | 1.1.0 | brought by another package | SHA-256 586594ad345b403bda8a794b0b8a9e34298238b86c2a7d7f15160b092fe9ef3d |
| jni_util | 1.0.0 | brought by another package | SHA-256 1ba86da04a5f2bf18fde2edb235587e70c5b0fc5bd4ba955f46b00942c3fc35f |
| leak_tracker | 11.0.2 | brought by another package | SHA-256 33e2e26bdd85a0112ec15400c8cbffea70d0f9c3407491f672a2fad47915e2de |
| leak_tracker_flutter_testing | 3.0.10 | brought by another package | SHA-256 1dbc140bb5a23c75ea9c4811222756104fbcd1a27173f0c34ca01e16bea473c1 |
| leak_tracker_testing | 3.0.2 | brought by another package | SHA-256 8d5a2d49f4a66b49744b23b018848400d23e54caf9463f4eb20df3eb8acb2eb1 |
| lints | 6.1.0 | brought by another package | SHA-256 12f842a479589fea194fe5c5a3095abc7be0c1f2ddfa9a0e76aed1dbd26a87df |
| listen | 1.0.1 | brought by another package | SHA-256 47501a08016a43fcad79252439d723f50f14f88fa7bfd8a177e0a417e5c9e1f2 |
| logging | 1.3.0 | brought by another package | SHA-256 c8245ada5f1717ed44271ed1c26b8ce85ca3228fd2ffdb75468ab01979309d61 |
| matcher | 0.12.20 | brought by another package | SHA-256 31bd099b47c10cd1aeb55146a2d46ce0277630ecef3f7dae54ad7873f36696cd |
| material_color_utilities | 0.13.0 | brought by another package | SHA-256 9c337007e82b1889149c82ed242ed1cb24a66044e30979c44912381e9be4c48b |
| material_ui | 1.13.0 | brought by another package | SHA-256 a18af9f26adffed477925df0217e9a34e0ec932c5a67cc5588a7fa1e21e1cad7 |
| meta | 1.19.0 | brought by another package | SHA-256 307249ce4ff29d58a18e97f6345f539382eb9c9c29ecda628900f31de0443dd9 |
| mime | 2.1.0 | brought by another package | SHA-256 bd47de35f07e27267e69c8c8b22edf9473bfee170a60d60fcc93730c5144b7f6 |
| mobile_scanner | 7.5.0 | phone app | SHA-256 175c62fc813c2bd762757359a2088f8cbdb72020cf85d4cd27fc4d3fe59be058 |
| native_toolchain_c | 0.19.3 | brought by another package | SHA-256 a1c26117c48cebe5677b0cf0e33a980a79a7c5577effc86f52e5a0d309cdcb60 |
| objective_c | 9.5.0 | brought by another package | SHA-256 b7fb95a6d9a4f009edd63dc5ac69f07420b23a16161c6dd8660290b59c602e8e |
| package_config | 3.0.0 | brought by another package | SHA-256 ffcf4cf3d6c0b74ac43708d9f56625506e8a68aa935abe9d267a7330f320eb5d |
| path | 1.9.1 | phone app | SHA-256 75cca69d1490965be98c73ceaea117e8a04dd21217b37b292c9ddbec0d955bc5 |
| path_parsing | 1.1.0 | brought by another package | SHA-256 883402936929eac138ee0a45da5b0f2c80f89913e6dc3bf77eb65b84b409c6ca |
| path_provider | 2.1.6 | phone app | SHA-256 a7f4874f987173da295a61c181b8ee71dab59b332a486b391babf26a1b884825 |
| path_provider_android | 2.3.1 | brought by another package | SHA-256 69cbd515a62b94d32a7944f086b2f82b4ac40a1d45bebfc00813a430ab2dabcd |
| path_provider_foundation | 2.6.0 | brought by another package | SHA-256 2a376b7d6392d80cd3705782d2caa734ca4727776db0b6ec36ef3f1855197699 |
| path_provider_linux | 2.2.2 | brought by another package | SHA-256 58c2005f147315b11e9b4a7bc889cd5203e250cba8e3f012dae259b4972b5c16 |
| path_provider_platform_interface | 2.1.3 | brought by another package | SHA-256 484838772624c3a4b94f1e44a3e19897fee738f2d5c4ce448443b0417f7c9dda |
| path_provider_windows | 2.3.0 | brought by another package | SHA-256 bd6f00dbd873bfb70d0761682da2b3a2c2fccc2b9e84c495821639601d81afe7 |
| pdf | 3.13.1 | phone app | SHA-256 6e40827f370d196e97c6611724d923a3d86c431ce8e2ce1e59edd03a67a1a6e6 |
| petitparser | 7.0.2 | brought by another package | SHA-256 91bd59303e9f769f108f8df05e371341b15d59e995e6806aefab827b58336675 |
| platform | 3.2.0 | brought by another package | SHA-256 a36d119c13416516a7b5913fbe8af8531e11633d784c550b2125f76c758524ec |
| plugin_platform_interface | 2.1.8 | tests of the phone app | SHA-256 4820fbfdb9478b1ebae27888254d445073732dae3d6ea81f0b7e06d5dedc3f02 |
| posix | 6.5.4 | brought by another package | SHA-256 613646d076944f3acc125830af935b48d4b8a57a388691547bbfd25b434f4d63 |
| pub_semver | 2.2.1 | brought by another package | SHA-256 261236774e8b1d69cfc6b9eabbc96c40f25e7a2d6b171f3385d4f65d5734fb24 |
| qr | 3.0.3 | brought by another package | SHA-256 2c0189dca64a3ab08dda7acd7911c89af2374f08eb4eaded3e8ef4609f3b9c8b |
| record_use | 1.1.1 | brought by another package | SHA-256 1cb8564af8d43b464294411db9217f5ec04891c6f22ee2c32d73ae05e88a6bd2 |
| riverpod | 3.5.0 | brought by another package | SHA-256 24cbce92e87088cae0dd06caac3876c0b3abfd084901e7a93a3254d6daf4937d |
| share_plus | 13.3.1 | phone app | SHA-256 db40767f130189d53f3ae8a6393c217ff4a492da1baff718a9873679c0c00224 |
| share_plus_platform_interface | 7.2.0 | brought by another package | SHA-256 365ef7379fc22507256adda3385152942ffce08935452bc972c2e52a0bebae41 |
| sky_engine | the one in Flutter | brought by another package | none here |
| source_span | 1.10.2 | brought by another package | SHA-256 56a02f1f4cd1a2d96303c0144c93bd6d909eea6bee6bf5a0e0b685edbd4c47ab |
| sqlite3 | 3.9.3 | phone app | SHA-256 8efa54b108f59226dbbadde218c7949e87ebccbe29eb9fa69d3dede486cb1e7d |
| stack_trace | 1.12.2 | brought by another package | SHA-256 277654b3034d17ac6f9f1cb5595db011b1d5d41e8806866db28e0abaa101c490 |
| state_notifier | 1.0.0 | brought by another package | SHA-256 b8677376aa54f2d7c58280d5a007f9e8774f1968d1fb1c096adcb4792fba29bb |
| stream_channel | 2.1.4 | brought by another package | SHA-256 969e04c80b8bcdf826f8f16579c7b14d780458bd97f56d107d3950fdbeef059d |
| string_scanner | 1.4.1 | brought by another package | SHA-256 921cd31725b72fe181906c6a94d987c78e3b98c2e205b397ea399d4054872b43 |
| term_glyph | 1.2.2 | brought by another package | SHA-256 7f554798625ea768a7518313e58f83891c7f5024f88e46e7182a4558850a4b8e |
| test_api | 0.7.12 | brought by another package | SHA-256 2a122cbe059f8b610d3a5415f42e255b6c17b1f21eee1d960f31080237fb4f11 |
| timezone | 0.11.2 | phone app | SHA-256 9f4e5a1a0e4fef7dd3424842c0575db01bfb7a11730e8d55753fcd5c5c98767b |
| typed_data | 1.4.0 | brought by another package | SHA-256 f9049c039ebfeb4cf7a7104a675823cd72dba8297f264b6637062516699fa006 |
| url_launcher | 6.3.3 | phone app | SHA-256 e8cc955c97e06df9879140a1fe301f3d493f01b7c62dec7f46834be31d7e9fda |
| url_launcher_android | 6.3.35 | brought by another package | SHA-256 b8073b1e5173d63afe1a18985a75896d72f759d3bc1817eb1ae8d26e8527cceb |
| url_launcher_ios | 6.4.2 | brought by another package | SHA-256 8faa1aab294f1ab4040b43660c887b0418d5fa4f0cffef76a484e6aa1092eb4a |
| url_launcher_linux | 3.2.3 | brought by another package | SHA-256 10f86fef4c2c43563fa6c211ff9cf757adf4d3ab762c56bd430664a947d70cd0 |
| url_launcher_macos | 3.2.6 | brought by another package | SHA-256 5e835a3b869c2d70325349c81c5a45c28e20791265b67b2669da6b08c5cd5201 |
| url_launcher_platform_interface | 2.3.2 | brought by another package | SHA-256 552f8a1e663569be95a8190206a38187b531910283c3e982193e4f2733f01029 |
| url_launcher_web | 2.4.3 | brought by another package | SHA-256 85c81589622fbc87c1c683aaea164d3604a7777495a79d91e39ffcdec39ddb34 |
| url_launcher_windows | 3.1.7 | brought by another package | SHA-256 6c8c27735f7fe778dce3d6e534d3b480ca58ad82432514c9d8c43bf94290e665 |
| uuid | 4.7.0 | phone app | SHA-256 83dbef912bd344d484f1fabbde8e38e83c81b1a78d77f15d22017325e12ba013 |
| vector_math | 2.4.0 | brought by another package | SHA-256 1d774bbdf6b72a0b12122fc1560c9c2d2a67db5a4a4cc2bd8a5c990ab20e3188 |
| vm_service | 15.4.0 | brought by another package | SHA-256 89b11d62e1040ee681af3b4f1c97a803ecbf010c6e8b9c5896ee5b08c3bf7b78 |
| web | 1.1.2 | brought by another package | SHA-256 e119e82ac4795c7925103b7cf3768191f33941b99e7ccffbd6c645201d9f606b |
| win32 | 6.4.0 | brought by another package | SHA-256 a0b93865d5644f11cf6a8c3f6db909f1ec168958b5805f6cc684adea957cd63d |
| xdg_directories | 1.1.0 | brought by another package | SHA-256 7a3f37b05d989967cdddcbb571f1ea834867ae2faa29725fd085180e0883aa15 |
| xml | 7.0.1 | brought by another package | SHA-256 67f0aff7be013d107995e9b75bf4e7f2c3ef2dfdb2c8e68024bba0a7fd5756a4 |
| yaml | 3.1.4 | brought by another package | SHA-256 f67cdd8e07d3c6329146aaef1ba043542b3134c12489f553ca9a7435d1068aea |

## Building the phone app for Android

| Name | Version | Where | Checksum |
|---|---|---|---|
| com.android.application | 9.1.0 | plugin in mobile/android/settings.gradle.kts | none here |
| com.android.tools:desugar_jdk_libs | 2.1.5 | library in mobile/android/app/build.gradle.kts | none here |
| com.google.gms.google-services | 4.4.3 | plugin in mobile/android/settings.gradle.kts | none here |
| dev.flutter.flutter-plugin-loader | 1.0.0 | plugin in mobile/android/settings.gradle.kts | none here |
| Gradle | 9.7.0 | builds the phone app | none here |
| org.jetbrains.kotlin.android | 2.4.0 | plugin in mobile/android/settings.gradle.kts | none here |
