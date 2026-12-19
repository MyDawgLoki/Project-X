//! Animation frame rates the Lighting "Animation target" setting accepts.
//! Rust owns the list; the shell labels each value "60 FPS" itself.
use crate::out_string;
use std::ffi::c_char;

/// Allowed frame rates, lowest first.
pub const FPS: &[u32] = &[15, 30, 60, 90, 120, 144, 165, 240];

/// True when v is one of the allowed frame rates.
pub fn fps_ok(v: u32) -> bool {
    FPS.contains(&v)
}

/// Newline-separated allowed values, lowest first.
#[no_mangle]
pub extern "C" fn px_fps_values() -> *mut c_char {
    out_string(Some(
        FPS.iter()
            .map(u32::to_string)
            .collect::<Vec<_>>()
            .join("\n"),
    ))
}

/// 1 when v is an allowed frame rate. Negative values are never allowed.
#[no_mangle]
pub extern "C" fn px_fps_ok(v: i32) -> i32 {
    crate::flag(u32::try_from(v).is_ok_and(fps_ok))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn only_listed_rates_pass() {
        for v in FPS {
            assert!(fps_ok(*v));
        }
        for v in [0, 1, 24, 59, 61, 100, 166, 241, 1000, u32::MAX] {
            assert!(!fps_ok(v), "{v}");
        }
    }

    #[test]
    fn list_is_sorted_and_unique() {
        assert!(FPS.windows(2).all(|w| w[0] < w[1]));
        assert_eq!(FPS.len(), 8);
    }

    #[test]
    fn exports_round_trip() {
        use std::ffi::{CStr, CString};
        unsafe {
            let p = px_fps_values();
            assert_eq!(
                CStr::from_ptr(p).to_str().unwrap(),
                "15\n30\n60\n90\n120\n144\n165\n240"
            );
            drop(CString::from_raw(p));
        }
        assert_eq!(px_fps_ok(60), 1);
        assert_eq!(px_fps_ok(61), 0);
        assert_eq!(px_fps_ok(-60), 0);
        assert_eq!(px_fps_ok(0), 0);
    }
}
