// SPDX-License-Identifier: MPL-2.0
// Copyright © 2026 Yuichiro Nakada / Project Lunaria

use crate::bridge::{Bytes, Output, output};

#[safer_ffi::ffi_export]
fn luna_file_path_bytes(parent: Option<Bytes<'_>>, child: Bytes<'_>) -> Output {
    output(resolve(parent.map(Bytes::as_slice), &child))
}

fn resolve(parent: Option<&[u8]>, child: &[u8]) -> Vec<u8> {
    let Some(parent) = parent else {
        return normalize(child).collect();
    };
    let parent = if parent.is_empty() { b"/" } else { parent };
    // Remove the child's root before joining, while retaining the parent's.
    let child = child
        .iter()
        .position(|&byte| byte != b'/')
        .map_or(&[][..], |start| &child[start..]);
    let separator = (!child.is_empty() && parent.iter().any(|&byte| byte != b'/')).then_some(b'/');
    normalize(parent).chain(separator).chain(normalize(child)).collect()
}

fn normalize(path: &[u8]) -> impl Iterator<Item = u8> + Clone + '_ {
    let len = path
        .iter()
        .rposition(|&byte| byte != b'/')
        .map_or(path.len().min(1), |index| index + 1);
    path[..len]
        .iter()
        .copied()
        .enumerate()
        .filter_map(|(i, byte)| (byte != b'/' || i == 0 || path[i - 1] != b'/').then_some(byte))
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::ffi::CStr;

    #[test]
    fn resolves_java_paths_as_bytes() {
        for (parent, child, result) in [
            (None, c"//storage///app/", c"/storage/app"),
            (Some(c""), c"a/", c"/a"),
            (Some(c"///"), c"//a", c"/a"),
            (Some(c"base//"), c"//a", c"base/a"),
            (Some(c"base"), c"///", c"base"),
            (Some(c"base"), c"", c"base"),
            (Some(c"/base"), c"../a", c"/base/../a"),
            (Some(c"/base"), c"a\\b/\xff", c"/base/a\\b/\xff"),
        ] {
            let parent = parent.map(CStr::to_bytes);
            assert_eq!(resolve(parent, child.to_bytes()), result.to_bytes());
        }
    }
}
