//! Lighting targets: which parts of the window and the new-tab page the Lighting effect draws on.
//! The selection is stored as one comma-separated string (canonical order, no duplicates, empty = none).
//! Older profiles saved a single "placement"; it is migrated here so the browser keeps the look it had.
use crate::{flag, out_string, text};
use std::ffi::c_char;

/// Every light target in the order the Settings list shows it (and the order saved lists use).
pub const TARGETS: [&str; 11] = [
    "Perimeter",
    "Header",
    "Header baseline",
    "Viewport",
    "Address",
    "Active tab",
    "Search bar",
    "Site tiles",
    "Weather card",
    "Quick links",
    "Toolbar buttons",
];

/// New profiles light the window edge and the address bar, which is what the browser always drew.
pub const DEFAULT: &str = "Perimeter,Address";

fn canonical(name: &str) -> Option<&'static str> {
    let name = name.trim();
    TARGETS
        .iter()
        .copied()
        .find(|t| t.eq_ignore_ascii_case(name))
}

/// Keeps the known targets, drops duplicates and unknown names, and returns them in canonical order.
pub fn normalize(list: &str) -> String {
    let wanted: Vec<&str> = list.split(',').filter_map(canonical).collect();
    TARGETS
        .iter()
        .filter(|t| wanted.contains(t))
        .copied()
        .collect::<Vec<_>>()
        .join(",")
}

/// The list to use for a profile or theme. targets is the saved lightTargets (None when the key is missing),
/// legacy the old single "placement" value.
/// - A saved list that is blank means "no lighting targets" and stays empty.
/// - A saved list with no valid name falls back to the default.
/// - With no saved list, a legacy placement becomes that target plus Address, because older versions
///   always drew the address-bar outline whatever the placement was.
pub fn resolve(targets: Option<&str>, legacy: Option<&str>) -> String {
    if let Some(list) = targets {
        if list.trim().is_empty() {
            return String::new();
        }
        let n = normalize(list);
        return if n.is_empty() { DEFAULT.to_string() } else { n };
    }
    match legacy.and_then(canonical) {
        Some(only) => normalize(&format!("{only},Address")),
        None => DEFAULT.to_string(),
    }
}

/// True when the target is in the list.
pub fn has(list: &str, target: &str) -> bool {
    let Some(target) = canonical(target) else {
        return false;
    };
    list.split(',')
        .any(|x| x.trim().eq_ignore_ascii_case(target))
}

unsafe fn optional<'a>(s: *const c_char) -> Option<&'a str> {
    if s.is_null() {
        None
    } else {
        Some(text(s))
    }
}

/// Validated, migrated lighting list. Pass NULL for a value that is not saved.
///
/// # Safety
/// Both inputs must be null or null-terminated UTF-8. Free the result with px_string_free.
#[no_mangle]
pub unsafe extern "C" fn px_light_targets(
    targets: *const c_char,
    legacy: *const c_char,
) -> *mut c_char {
    out_string(Some(resolve(optional(targets), optional(legacy))))
}

/// Newline-separated names of every target, in display order.
#[no_mangle]
pub extern "C" fn px_light_target_names() -> *mut c_char {
    out_string(Some(TARGETS.join("\n")))
}

/// 1 when the list contains the target.
///
/// # Safety
/// Both inputs must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_light_has(list: *const c_char, target: *const c_char) -> i32 {
    flag(has(text(list), text(target)))
}

/// Max stroke width in px for this target. None = uncapped (use the user's width as-is).
/// Small elements keep a thin line so buttons, tiles and pills stay readable.
pub fn trim_cap(target: &str) -> Option<u32> {
    match canonical(target)? {
        "Toolbar buttons" => Some(2),
        "Site tiles" | "Quick links" => Some(3),
        "Search bar" | "Weather card" => Some(4),
        _ => None,
    }
}

/// JSON object of the capped targets only, in display order, like {"Search bar":4,"Site tiles":3,...}.
/// A target that is missing is uncapped, so the shell reads it as CAPS[name] ?? Infinity.
pub fn trim_caps_json() -> String {
    let pairs: Vec<String> = TARGETS
        .iter()
        .filter_map(|t| trim_cap(t).map(|c| format!("\"{t}\":{c}")))
        .collect();
    format!("{{{}}}", pairs.join(","))
}

/// Trim cap for a target: the cap in px, -1 when the target is known but uncapped, 0 when the name is unknown.
///
/// # Safety
/// Target must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_light_trim_cap(target: *const c_char) -> i32 {
    let target = text(target);
    match (canonical(target), trim_cap(target)) {
        (None, _) => 0,
        (Some(_), None) => -1,
        (Some(_), Some(cap)) => cap as i32,
    }
}

/// JSON object of every capped target and its cap. Uncapped targets are left out.
#[no_mangle]
pub extern "C" fn px_light_trim_caps_json() -> *mut c_char {
    out_string(Some(trim_caps_json()))
}

#[cfg(test)]
mod trim_tests {
    use super::*;

    #[test]
    fn small_targets_are_capped() {
        assert_eq!(trim_cap("Toolbar buttons"), Some(2));
        assert_eq!(trim_cap("Search bar"), Some(4));
        assert_eq!(trim_cap("Site tiles"), Some(3));
        assert_eq!(trim_cap("Weather card"), Some(4));
        assert_eq!(trim_cap("Quick links"), Some(3));
    }

    #[test]
    fn large_and_unknown_targets_are_uncapped() {
        for t in [
            "Perimeter",
            "Header",
            "Header baseline",
            "Viewport",
            "Address",
            "Active tab",
        ] {
            assert_eq!(trim_cap(t), None, "{t}");
        }
        assert_eq!(trim_cap("Nope"), None);
        assert_eq!(trim_cap(""), None);
    }

    #[test]
    fn names_match_like_the_rest_of_lighting() {
        assert_eq!(trim_cap(" search BAR "), Some(4));
        assert_eq!(trim_cap("Header"), None);
    }

    #[test]
    fn caps_json_lists_only_capped_targets_in_display_order() {
        assert_eq!(
            trim_caps_json(),
            r#"{"Search bar":4,"Site tiles":3,"Weather card":4,"Quick links":3,"Toolbar buttons":2}"#
        );
    }

    #[test]
    fn every_capped_target_is_a_real_target() {
        let n = TARGETS.iter().filter(|t| trim_cap(t).is_some()).count();
        assert_eq!(n, 5);
    }

    #[test]
    fn trim_exports_use_minus_one_and_zero() {
        use std::ffi::{CStr, CString};
        unsafe {
            let c = |s: &str| CString::new(s).unwrap();
            assert_eq!(px_light_trim_cap(c("Toolbar buttons").as_ptr()), 2);
            assert_eq!(px_light_trim_cap(c("Weather card").as_ptr()), 4);
            assert_eq!(px_light_trim_cap(c("Viewport").as_ptr()), -1);
            assert_eq!(px_light_trim_cap(c("Sideways").as_ptr()), 0);
            assert_eq!(px_light_trim_cap(std::ptr::null()), 0);
            let p = px_light_trim_caps_json();
            assert_eq!(CStr::from_ptr(p).to_str().unwrap(), trim_caps_json());
            drop(CString::from_raw(p));
        }
    }
}

/// How far, in CSS px, a trim edge may sit from its element's edge and still count as aligned.
pub const RECT_TOLERANCE: f64 = 2.0;

/// True when two rectangles [left, top, right, bottom] agree on every edge within the tolerance.
pub fn rects_match(a: [f64; 4], b: [f64; 4], tolerance: f64) -> bool {
    let tolerance = if tolerance.is_finite() && tolerance >= 0.0 {
        tolerance
    } else {
        RECT_TOLERANCE
    };
    a.iter().chain(b.iter()).all(|v| v.is_finite())
        && a.iter()
            .zip(b.iter())
            .all(|(x, y)| (x - y).abs() <= tolerance)
}

#[no_mangle]
pub extern "C" fn px_light_rect_tolerance() -> f64 {
    RECT_TOLERANCE
}

/// 1 when the rectangles a and b (left, top, right, bottom) agree within tolerance px.
#[no_mangle]
pub extern "C" fn px_light_rects_match(
    al: f64,
    at: f64,
    ar: f64,
    ab: f64,
    bl: f64,
    bt: f64,
    br: f64,
    bb: f64,
    tolerance: f64,
) -> i32 {
    flag(rects_match([al, at, ar, ab], [bl, bt, br, bb], tolerance))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn normalize_orders_dedupes_and_drops_unknown() {
        assert_eq!(
            normalize("Weather card, Perimeter,perimeter,Nope,,Address"),
            "Perimeter,Address,Weather card"
        );
        assert_eq!(normalize(""), "");
        assert_eq!(
            normalize("Header baseline,Header"),
            "Header,Header baseline"
        );
        assert_eq!(normalize(&TARGETS.join(",")), TARGETS.join(","));
    }

    #[test]
    fn saved_lists_win_and_none_is_allowed() {
        assert_eq!(
            resolve(Some("Site tiles,Search bar"), Some("Header")),
            "Search bar,Site tiles"
        );
        assert_eq!(resolve(Some(""), Some("Header")), "");
        assert_eq!(resolve(Some("  "), None), "");
        assert_eq!(resolve(Some("garbage"), None), DEFAULT);
    }

    #[test]
    fn legacy_placement_migrates_with_the_address_outline() {
        assert_eq!(resolve(None, Some("Perimeter")), "Perimeter,Address");
        assert_eq!(resolve(None, Some("Header")), "Header,Address");
        assert_eq!(
            resolve(None, Some("Header baseline")),
            "Header baseline,Address"
        );
        assert_eq!(resolve(None, Some("Active tab")), "Address,Active tab");
        assert_eq!(resolve(None, Some("Address")), "Address");
        assert_eq!(resolve(None, Some("Sideways")), DEFAULT);
        assert_eq!(resolve(None, None), DEFAULT);
    }

    #[test]
    fn has_matches_whole_names_only() {
        assert!(has("Header baseline,Address", "Header baseline"));
        assert!(!has("Header baseline", "Header"));
        assert!(has("Perimeter", "perimeter"));
        assert!(!has("", "Perimeter"));
        assert!(!has("Perimeter", "Unknown"));
    }

    #[test]
    fn exports_round_trip_and_guard_null() {
        use std::ffi::{CStr, CString};
        unsafe {
            let a = CString::new("Quick links,Toolbar buttons").unwrap();
            let p = px_light_targets(a.as_ptr(), std::ptr::null());
            assert_eq!(
                CStr::from_ptr(p).to_str().unwrap(),
                "Quick links,Toolbar buttons"
            );
            drop(CString::from_raw(p));
            let p = px_light_targets(std::ptr::null(), std::ptr::null());
            assert_eq!(CStr::from_ptr(p).to_str().unwrap(), DEFAULT);
            drop(CString::from_raw(p));
            let names = px_light_target_names();
            assert_eq!(
                CStr::from_ptr(names).to_str().unwrap().lines().count(),
                TARGETS.len()
            );
            drop(CString::from_raw(names));
            let l = CString::new("Viewport").unwrap();
            let t = CString::new("Viewport").unwrap();
            assert_eq!(px_light_has(l.as_ptr(), t.as_ptr()), 1);
            assert_eq!(px_light_has(std::ptr::null(), t.as_ptr()), 0);
        }
    }

    #[test]
    fn rect_tolerance() {
        assert_eq!(px_light_rect_tolerance(), 2.0);
        let a = [10.0, 20.0, 110.0, 60.0];
        assert!(rects_match(a, [11.5, 18.5, 110.0, 61.9], 2.0));
        assert!(!rects_match(a, [10.0, 23.0, 110.0, 63.0], 2.0));
        assert!(!rects_match(a, [10.0, f64::NAN, 110.0, 60.0], 2.0));
        assert!(rects_match(a, [10.0, 21.0, 110.0, 60.0], -1.0));
        assert_eq!(
            px_light_rects_match(0.0, 0.0, 10.0, 10.0, 1.0, 0.0, 10.0, 10.0, 2.0),
            1
        );
        assert_eq!(
            px_light_rects_match(0.0, 0.0, 10.0, 10.0, 3.0, 0.0, 10.0, 10.0, 2.0),
            0
        );
    }
}
