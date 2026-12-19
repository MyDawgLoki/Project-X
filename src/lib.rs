//! Project-X privacy and navigation policy.
mod consent;
mod mcp;
mod pipe;
// Wave 5: core logic moved out of the C# shell.
pub mod helpers;
pub mod local;
pub mod perf;
// Wave 6: browser policy from v1.0.3 and the Dec 13 fixes.
pub mod adrules;
pub mod fps;
pub mod hints;
pub mod lighting;
pub mod policy;
// Wave 9: audit fixes. Tab preservation, launch requests, persistence and sync decisions.
pub mod persist;
#[cfg(windows)]
pub mod storage;
pub mod tabs;
use std::collections::HashSet;
use std::ffi::{c_char, CStr, CString};
use std::sync::RwLock;

const BASE: &str = include_str!("domains.txt");
static BLOCKED: RwLock<Option<HashSet<String>>> = RwLock::new(None);
static EXCEPTIONS: RwLock<Option<HashSet<String>>> = RwLock::new(None);

pub(crate) unsafe fn text<'a>(s: *const c_char) -> &'a str {
    if s.is_null() {
        return "";
    }
    CStr::from_ptr(s).to_str().unwrap_or_default()
}

pub(crate) fn flag(value: bool) -> i32 {
    i32::from(value)
}

/// Hands an owned UTF-8 string to the caller, or null. The caller frees it with px_string_free.
pub(crate) fn out_string(value: Option<String>) -> *mut c_char {
    value
        .and_then(|v| CString::new(v).ok())
        .map_or(std::ptr::null_mut(), CString::into_raw)
}

/// # Safety
/// Text must be null or a pointer returned by a px_ function of this library, freed only once.
#[no_mangle]
pub unsafe extern "C" fn px_string_free(text: *mut c_char) {
    if !text.is_null() {
        drop(CString::from_raw(text));
    }
}

fn rules(lines: &str) -> HashSet<String> {
    lines
        .lines()
        .filter_map(|line| {
            let item = line.trim();
            if item.starts_with(['#', '!']) {
                return None;
            }
            let domain = item.trim_start_matches("||").trim_end_matches('^');
            if domain.contains('.')
                && domain
                    .bytes()
                    .all(|c| c.is_ascii_alphanumeric() || c == b'.' || c == b'-')
            {
                Some(domain.to_ascii_lowercase())
            } else {
                None
            }
        })
        .collect()
}

/// # Safety
/// Both inputs must be valid null-terminated UTF-8 for the duration of the call.
#[no_mangle]
pub unsafe extern "C" fn configure(extra: *const c_char, exceptions: *const c_char) -> usize {
    let mut list = rules(BASE);
    list.extend(rules(text(extra)));
    let count = list.len();
    *BLOCKED.write().unwrap() = Some(list);
    *EXCEPTIONS.write().unwrap() = Some(rules(text(exceptions)));
    count
}

fn matches(mut host: &str, list: &HashSet<String>) -> bool {
    loop {
        if list.contains(host) {
            return true;
        }
        match host.split_once('.') {
            Some((_, parent)) => host = parent,
            None => return false,
        }
    }
}

/// # Safety
/// Host and site are null-terminated IDNA host names from the Windows URI parser.
#[no_mangle]
pub unsafe extern "C" fn blocked(host: *const c_char, site: *const c_char) -> i32 {
    let site = text(site).trim_end_matches('.');
    if EXCEPTIONS
        .read()
        .unwrap()
        .as_ref()
        .is_some_and(|set| set.contains(site))
    {
        return 0;
    }
    let host = text(host).trim_end_matches('.');
    i32::from(
        BLOCKED
            .read()
            .unwrap()
            .as_ref()
            .is_some_and(|set| matches(host, set)),
    )
}

/// # Safety
/// Key must be null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn tracking_key(key: *const c_char) -> i32 {
    let key = text(key).to_ascii_lowercase();
    i32::from(
        key.starts_with("utm_")
            || matches!(
                key.as_str(),
                "fbclid"
                    | "gclid"
                    | "msclkid"
                    | "dclid"
                    | "mc_cid"
                    | "mc_eid"
                    | "igshid"
                    | "twclid"
                    | "gbraid"
                    | "wbraid"
                    | "ttclid"
            ),
    )
}

#[no_mangle]
pub extern "C" fn evaluate(locked: i32, age_ms: i64, equal: i32) -> i32 {
    if locked != 0 || !(0..30_000).contains(&age_ms) {
        return 0;
    }
    if equal == 1 {
        1
    } else {
        -1
    }
}

#[no_mangle]
pub extern "C" fn can_sleep(flags: u32, idle_seconds: u64, delay_minutes: u32) -> i32 {
    // Flags protect active, pinned, downloading, audible and explicitly exempt tabs.
    i32::from(flags == 0 && delay_minutes > 0 && idle_seconds >= 60 * u64::from(delay_minutes))
}

#[no_mangle]
pub extern "C" fn permissions(
    mode: u32,
    external: u32,
    network_required: u32,
    connected: u32,
) -> u32 {
    if network_required != 0 && connected == 0 {
        return 0;
    }
    if external != 0 || mode >= 2 {
        return 1;
    } // deny
    if mode == 1 {
        return 2;
    } // previously approved sites
    3 // ask
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn domain_boundaries() {
        let set = rules("! x\n||ads.example.com^\n");
        assert!(matches("images.ads.example.com", &set));
        assert!(!matches("badads.example.com", &set));
        assert!(!matches("ads.example.com.test", &set));
    }
    #[test]
    fn paste_guards() {
        assert_eq!(evaluate(0, 29999, 1), 1);
        assert_eq!(evaluate(0, 30000, 1), 0);
        assert_eq!(evaluate(0, 2, 0), -1);
        assert_eq!(evaluate(1, 0, 1), 0);
    }
    #[test]
    fn media_awake() {
        assert_eq!(can_sleep(8, 600, 5), 0);
        assert_eq!(can_sleep(0, 300, 5), 1);
        assert_eq!(can_sleep(0, 500, 0), 0);
    }
    #[test]
    fn owned_strings_round_trip() {
        let p = out_string(Some("file:///C:/a.html".into()));
        assert_eq!(unsafe { text(p) }, "file:///C:/a.html");
        unsafe { px_string_free(p) };
        assert!(out_string(None).is_null());
        assert!(out_string(Some("nul\0inside".into())).is_null());
        unsafe { px_string_free(std::ptr::null_mut()) };
        assert_eq!(unsafe { text(std::ptr::null()) }, "");
    }
    #[test]
    fn fail_closed() {
        assert_eq!(permissions(0, 0, 1, 0), 0);
        assert_eq!(permissions(2, 0, 0, 1), 1);
        assert_eq!(permissions(0, 0, 0, 0), 3);
    }
}
