// SPDX-License-Identifier: MPL-2.0

use core::ffi::c_int;

pub(crate) const E2BIG: c_int = 7;
pub(crate) const EFAULT: c_int = 14;
pub(crate) const EINVAL: c_int = 22;
#[cfg(windows)]
pub(crate) const EOVERFLOW: c_int = 132;
#[cfg(target_os = "linux")]
pub(crate) const EOVERFLOW: c_int = 75;
#[cfg(target_os = "macos")]
pub(crate) const EOVERFLOW: c_int = 84;

pub(crate) fn set(error: c_int) {
    unsafe { errno_location().write(error) };
}

#[cfg(test)]
pub(crate) fn get() -> c_int {
    unsafe { errno_location().read() }
}

unsafe extern "C" {
    #[cfg_attr(windows, link_name = "_errno")]
    #[cfg_attr(target_os = "linux", link_name = "__errno_location")]
    #[cfg_attr(target_os = "macos", link_name = "__error")]
    fn errno_location() -> *mut c_int;
}
