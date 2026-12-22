#![cfg_attr(not(windows), no_std)]

#[cfg(windows)]
mod luna_epic_windows;

mod luna_epic_browser;
pub use luna_epic_browser::valid_return;
mod luna_rlimit;
mod luna_window_fit;
