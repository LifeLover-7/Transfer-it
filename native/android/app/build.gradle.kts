plugins {
    id("com.android.application")
}

android {
    namespace = "ir.pul.transfer"
    compileSdk = 34

    defaultConfig {
        // Kept as ir.pul.transfer on purpose: changing the applicationId would make the
        // app a different app and future APKs could not update the installed one.
        applicationId = "ir.pul.transfer"
        minSdk = 23
        targetSdk = 34
        versionCode = 3
        versionName = "1.3"
    }

    // One fixed signing key (native/android/keystore/pol-release.p12) is used for every
    // build, debug and release, so each new APK installs over the previous one as an
    // update. It is a shared key for a free side-loaded app, not a secret.
    signingConfigs {
        create("pol") {
            storeFile = file("../keystore/pol-release.p12")
            storePassword = "pol-local-transfer"
            keyAlias = "pol"
            keyPassword = "pol-local-transfer"
        }
    }

    buildTypes {
        debug {
            signingConfig = signingConfigs.getByName("pol")
        }
        release {
            isMinifyEnabled = false
            signingConfig = signingConfigs.getByName("pol")
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

dependencies {
    // Pure-Java QR decoder used by the live in-app scanner; no Play Services, works offline.
    implementation("com.google.zxing:core:3.5.3")
}
