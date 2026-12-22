use std::{env, process::ExitCode};

fn main() -> ExitCode {
    let mut args = env::args_os().skip(1);
    let (Some(apk), None, Ok(cwd)) = (args.next(), args.next(), env::current_dir()) else {
        return ExitCode::from(2);
    };
    println!("cwd={}\napk={}", cwd.display(), apk.display());
    for name in [
        "SSL_CERT_FILE",
        "LUNARIA_GUEST_LIBC",
        "LUNARIA_GL_BATCH",
        "LUNARIA_A64_FASTMEM",
        "LUNARIA_SIDESWIPE_ASTC",
        "LUNARIA_COMPOSITOR",
        "LUNARIA_RESIZE_MODE",
        "LUNARIA_LOCALE",
        "LUNARIA_TIMEZONE",
        "LUNARIA_SHOW_FPS",
        "LUNARIA_EPIC_BROWSER",
        "LUNARIA_EPIC_RETURN",
        "LUNARIA_TIMER_1MS",
    ] {
        let Ok(value) = env::var(name) else {
            return ExitCode::from(3);
        };
        println!("{name}={value}");
    }
    ExitCode::from(37)
}
