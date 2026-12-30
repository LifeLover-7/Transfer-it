plugins {
    id("com.android.application")
}

android {
    namespace = "ir.pul.transfer"
    compileSdk = 34

    defaultConfig {
        applicationId = "ir.pul.transfer"
        minSdk = 23
        targetSdk = 34
        versionCode = 1
        versionName = "1.0"
    }

    buildTypes {
        release {
            isMinifyEnabled = false
        }
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

dependencies {
    // Pure-Java QR decoder used by the "scan QR" button; no Play Services, works offline.
    implementation("com.google.zxing:core:3.5.3")
}
