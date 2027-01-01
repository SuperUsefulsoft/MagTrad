import java.util.Properties

plugins { id("com.android.application"); kotlin("android") }

// The key that signs the app. Without the "signing" folder the app is built, but not signed.
val signing = rootProject.file("signing/signing.properties").takeIf { it.exists() }?.let { f -> Properties().apply { f.inputStream().use(::load) } }

/** The name, ID, developer and contact address in gradle.properties. */
fun own(key: String) = providers.gradleProperty("app.$key").getOrElse("")
val asBundle = gradle.startParameter.taskNames.any { "bundle" in it.lowercase() }

android {
    namespace = "app.comictranslator"
    compileSdk = 36
    defaultConfig {
        applicationId = own("id")
        resValue("string", "app_name", own("name")); resValue("string", "developer", own("developer")); resValue("string", "contact", own("contact"))
        if (asBundle) ndk { abiFilters += listOf("arm64-v8a", "armeabi-v7a", "x86_64") }
        minSdk = 28
        targetSdk = 36
        versionCode = 3
        versionName = "1.2"
    }
    signingConfigs {
        if (signing != null) create("own") {
            storeFile = rootProject.file("signing/" + signing.getProperty("file"))
            storePassword = signing.getProperty("password"); keyPassword = signing.getProperty("password"); keyAlias = signing.getProperty("alias")
        }
    }
    buildTypes {
        release {
            signingConfig = signingConfigs.findByName("own")
        }
    }
    // One small APK for each kind of processor. Almost all devices are arm64; the other is for older 32-bit ones, and x86_64 for the emulator.
    splits { abi { isEnable = !asBundle; reset(); include("arm64-v8a", "armeabi-v7a", "x86_64") } }
    packaging { jniLibs { useLegacyPackaging = true }; dex { useLegacyPackaging = true } } // compressed, for a small download
    compileOptions { sourceCompatibility = JavaVersion.VERSION_17; targetCompatibility = JavaVersion.VERSION_17 }
    sourceSets["main"].java.srcDir("src/main/kotlin")
}
kotlin { compilerOptions { jvmTarget.set(org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17) } }

dependencies {
    implementation(project(":core"))
    implementation("androidx.core:core-ktx:1.17.0")
    implementation("androidx.activity:activity-ktx:1.11.0")
    implementation("androidx.lifecycle:lifecycle-runtime-ktx:2.9.4")
    implementation("androidx.recyclerview:recyclerview:1.4.0")
    implementation("androidx.webkit:webkit:1.14.0")
    implementation("androidx.viewpager2:viewpager2:1.1.0")
    implementation("org.jetbrains.kotlinx:kotlinx-coroutines-android:1.10.2")
    implementation("com.google.mlkit:text-recognition-japanese:16.0.1")
    implementation("com.google.mlkit:text-recognition-chinese:16.0.1")
    implementation("com.google.mlkit:text-recognition-korean:16.0.1")
    implementation("com.google.mlkit:text-recognition:16.0.1")
    implementation("com.google.mlkit:text-recognition-devanagari:16.0.1")
    implementation("com.google.mlkit:language-id:17.0.6")
    implementation("com.google.mlkit:translate:17.0.3")
}
