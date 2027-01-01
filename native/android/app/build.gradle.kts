plugins {
    id("com.android.application")
}

// Signing is provided through environment variables (GitHub Actions secrets in CI).
// Never commit a keystore or its passwords to this repository.
val keystorePath = System.getenv("PUL_KEYSTORE_PATH")
val storePasswordEnv = System.getenv("PUL_STORE_PASSWORD")
val keyAliasEnv = System.getenv("PUL_KEY_ALIAS")
val keyPasswordEnv = System.getenv("PUL_KEY_PASSWORD")
val hasSigning = listOf(keystorePath, storePasswordEnv, keyAliasEnv, keyPasswordEnv)
    .all { !it.isNullOrBlank() }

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

    signingConfigs {
        if (hasSigning) {
            create("pol") {
                storeFile = file(keystorePath!!)
                storePassword = storePasswordEnv
                keyAlias = keyAliasEnv
                keyPassword = keyPasswordEnv
            }
        }
    }

    buildTypes {
        debug {
            if (hasSigning) signingConfig = signingConfigs.getByName("pol")
        }
        release {
            isMinifyEnabled = false
            if (hasSigning) signingConfig = signingConfigs.getByName("pol")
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
