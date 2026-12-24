import java.util.Properties

plugins {
    id("com.android.application")
    // The Flutter Gradle Plugin must be applied after the Android and Kotlin Gradle plugins.
    id("dev.flutter.flutter-gradle-plugin")
}

// The owner's own signing key. android/key.properties (git-ignored) says where it is:
// storePassword, keyPassword, keyAlias and storeFile.
val signingFile = rootProject.file("key.properties")
val hasSigningKey = signingFile.exists()
val signing = Properties()
if (hasSigningKey) {
    signingFile.inputStream().use { signing.load(it) }
} else if (gradle.startParameter.taskNames.any { it.contains("release", ignoreCase = true) }) {
    logger.warn("android/key.properties is not there: this release build is signed with the debug key. Google Play does not take it.")
}

android {
    namespace = "com.dharoon.thambi_phone"
    compileSdk = 37  // flutter_local_notifications needs 37
    ndkVersion = flutter.ndkVersion

    compileOptions {
        // flutter_local_notifications uses java.time on older Androids.
        isCoreLibraryDesugaringEnabled = true
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }

    defaultConfig {
        applicationId = "com.dharoon.thambi.phone"
        // You can update the following values to match your application needs.
        // For more information, see: https://flutter.dev/to/review-gradle-config.
        minSdk = flutter.minSdkVersion
        targetSdk = flutter.targetSdkVersion
        // Uses the version code from pubspec.yaml. When using split APKs, 1000 * ABI_VERSION
        // is added automatically by Flutter. (https://developer.android.com/studio/build/configure-apk-splits#configure-APK-versions)
        // You can force using the value of versionCode by specifying the `-P force-version-code-ignoring-abi=true`
        // flag during build.
        versionCode = flutter.versionCode
        versionName = flutter.versionName
    }

    signingConfigs {
        if (hasSigningKey) {
            create("release") {
                keyAlias = signing.getProperty("keyAlias")
                keyPassword = signing.getProperty("keyPassword")
                storeFile = signing.getProperty("storeFile")?.let { file(it) }
                storePassword = signing.getProperty("storePassword")
            }
        }
    }

    buildTypes {
        release {
            signingConfig = signingConfigs.getByName(if (hasSigningKey) "release" else "debug")
            // Leaves out code and pictures nobody uses. Flutter adds its own rules and
            // proguard-rules.pro; res/raw/keep.xml names what is only used by name.
            isMinifyEnabled = true
            isShrinkResources = true
        }
    }
}

kotlin {
    compilerOptions {
        jvmTarget = org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17
    }
}

flutter {
    source = "../.."
}

dependencies {
    coreLibraryDesugaring("com.android.tools:desugar_jdk_libs:2.1.5")
}

// Notifications need android/app/google-services.json from the Firebase console (git-ignored).
// Without it the app builds and runs with notifications off.
if (file("google-services.json").exists()) {
    apply(plugin = "com.google.gms.google-services")
}
