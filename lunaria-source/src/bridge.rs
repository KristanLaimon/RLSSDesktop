// SPDX-License-Identifier: MPL-2.0
//! Borrowed inputs and owned results for callers in the transitional native build.

pub(crate) use safer_ffi::prelude::c_slice as slice;

pub(crate) type Bytes<'a> = slice::Ref<'a, u8>;
pub(crate) type Buffer<'a> = slice::Mut<'a, u8>;
pub(crate) type Output = slice::Box<u8>;

pub(crate) fn output(bytes: Vec<u8>) -> Output {
    bytes.into_boxed_slice().into()
}

#[safer_ffi::ffi_export]
fn luna_output_release(bytes: Output) {
    drop(bytes);
}
