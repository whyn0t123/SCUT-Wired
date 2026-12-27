fn main() {
    println!(
        "cargo:rustc-env=DRCOM_BUILD_TARGET={}",
        std::env::var("TARGET").expect("Cargo build target")
    );
    println!("cargo:rerun-if-changed=build.rs");
    // Resolve the user-mode wait functions before older windows-sys archives
    // can resolve them to vertdll.dll in unoptimized MinGW builds.
    if std::env::var("TARGET").as_deref() == Ok("x86_64-pc-windows-gnu") {
        println!("cargo:rustc-link-lib=synchronization");
        for name in ["WaitOnAddress", "WakeByAddressAll", "WakeByAddressSingle"] {
            println!("cargo:rustc-link-arg=-Wl,--undefined=__imp_{name}");
        }
    }
    // Inspection commands and packet-free tests must run before Npcap is
    // installed. Real capture still loads the official runtime when first used.
    if std::env::var("CARGO_CFG_TARGET_OS").as_deref() == Ok("windows")
        && std::env::var("CARGO_CFG_TARGET_ENV").as_deref() == Ok("msvc")
    {
        for argument in [
            "/DELAYLOAD:Packet.dll",
            "/DELAYLOAD:wpcap.dll",
            "delayimp.lib",
        ] {
            println!("cargo:rustc-link-arg={argument}");
        }
    }
}
