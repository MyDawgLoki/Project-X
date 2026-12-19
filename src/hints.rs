//! Hover hints for settings and the sidebar overlay. Rust owns the text; the shell and the overlay only draw the tooltip.
//! One sentence per setting key. Self-explanatory on/off switches have no entry on purpose.
//! Keys starting with "a:" belong to buttons and "o:" to the sidebar overlay's gauges.
use crate::{out_string, text};
use std::ffi::c_char;

/// Setting key and hint text, in the order the old hints.js listed them.
pub const HINTS: &[(&str, &str)] = &[
    (
        "rgb",
        r#"Draws a moving rainbow trim around the window edge and overrides the lighting choices below."#,
    ),
    (
        "bg",
        r#"Color of the window and new-tab page behind everything else."#,
    ),
    ("surface", r#"Base color of the toolbar."#),
    (
        "accent",
        r#"Main highlight color for the logo, active controls, borders and the lighting."#,
    ),
    (
        "second",
        r#"Partner color used with the accent in the logo and in two-color lighting such as Colorflow, Wave and Gradient."#,
    ),
    (
        "frame",
        r#"Window style; RGB forces the Spectrum lighting, Neon forces a bright static glow and Minimal uses the compact header."#,
    ),
    (
        "radius",
        r#"Corner roundness in pixels for the window and its lighting trim."#,
    ),
    (
        "size",
        r#"Base text size of the browser interface in pixels."#,
    ),
    (
        "fit",
        r#"How the wallpaper is sized: Cover fills the page, Fit shows all of it, Stretch distorts it, Tile repeats it and Center keeps its size."#,
    ),
    ("dim", r#"Darkens the wallpaper by this percentage."#),
    ("blur", r#"Blurs the wallpaper by this many pixels."#),
    (
        "slide",
        r#"Seconds between wallpaper changes when you have more than one wallpaper."#,
    ),
    (
        "effect",
        r#"The lighting animation drawn on every Light location you select; Off turns all lighting off."#,
    ),
    (
        "lightTargets",
        r#"Choose which parts of the window and the new-tab page get the lighting; any combination works, including none."#,
    ),
    (
        "width",
        r#"Thickness of the lighting line in pixels, capped on small elements such as buttons, tiles and pills."#,
    ),
    (
        "direction",
        r#"Which way the lighting travels around each element; Alternate swings back and forth."#,
    ),
    ("speed", r#"How fast the lighting animates."#),
    (
        "glow",
        r#"Strength of the soft halo around the lighting line."#,
    ),
    ("brightness", r#"How bright the lighting is."#),
    (
        "opacity",
        r#"How see-through the lighting is; lower values let what is behind it show through."#,
    ),
    (
        "fps",
        r#"Target frame rate for the lighting animation; higher is smoother but uses more processing."#,
    ),
    (
        "shader",
        r#"Applies a color filter to the wallpaper and the new-tab page."#,
    ),
    (
        "tileStyle",
        r#"Glass keeps the translucent look, Solid fills with the toolbar color and Outline draws only an accent border."#,
    ),
    ("tileSize", r#"Width of each new-tab tile in pixels."#),
    ("tileRadius", r#"Corner roundness of each new-tab tile."#),
    (
        "iconSize",
        r#"Size of toolbar and sidebar icons in pixels."#,
    ),
    (
        "railSide",
        r#"Which side of the window the sidebar sits on, or hide it."#,
    ),
    ("font", r#"Font used across the browser interface."#),
    (
        "tabs",
        r#"Where the tab strip sits: top, left, right or bottom."#,
    ),
    (
        "shortcuts",
        r#"Override keyboard shortcuts, one per line, like Ctrl+G=history."#,
    ),
    (
        "home",
        r#"Page the first tab opens at startup; leave it empty for the dashboard."#,
    ),
    (
        "search",
        r#"Search engine used for words typed in the address bar or the new-tab search box."#,
    ),
    (
        "keepDays",
        r#"Deletes history older than this many days when Project-X starts; 0 keeps everything."#,
    ),
    (
        "mode",
        r#"Hardened uses a private profile and denies new permissions, and Lockdown also disables page scripts and downloads."#,
    ),
    (
        "requireVpn",
        r#"Blocks web traffic unless Windows reports an active VPN profile, which cannot prove that traffic is actually routed through it."#,
    ),
    (
        "extensions",
        r#"Allows unpacked Chromium extensions to be installed; changing it restarts Project-X."#,
    ),
    (
        "domains",
        r#"Extra domains to block, one per line, on top of the built-in and subscribed lists."#,
    ),
    (
        "sleep",
        r#"Puts background tabs to sleep after this many idle minutes to free memory, while active, pinned, loading and playing tabs stay awake; 0 turns it off."#,
    ),
    (
        "clean",
        r#"Removes known tracking parameters, such as utm_ tags and click IDs, from addresses before pages load."#,
    ),
    (
        "detect",
        r#"Notices sign-in forms on pages so the vault can offer to fill them."#,
    ),
    (
        "paywall",
        r#"Offers an Archive.is copy when a page looks paywalled."#,
    ),
    (
        "hello",
        r#"Asks for Windows Hello before the vault opens or its logins are used."#,
    ),
    (
        "reauth",
        r#"Asks you to confirm again before the vault fills, reveals or copies a login."#,
    ),
    (
        "tor",
        r#"Lets the toolbar onion open a Tor window through localhost 9050; turning it off closes any Tor window."#,
    ),
    (
        "gpu",
        r#"Uses the graphics card to draw pages; changing it restarts Project-X."#,
    ),
    (
        "zoom",
        r#"Default zoom for every site that does not have its own zoom."#,
    ),
    (
        "limitRam",
        r#"When Project-X passes the memory target, the oldest inactive tabs sleep and memory is trimmed."#,
    ),
    (
        "ramTarget",
        r#"Memory in MB above which inactive tabs are put to sleep and memory is trimmed."#,
    ),
    (
        "downloadPath",
        r#"Folder where regular downloads are saved; empty uses the system default."#,
    ),
    (
        "mediaDownloadPath",
        r#"Folder for media saved with the video downloader; empty uses your Windows Videos folder."#,
    ),
    (
        "quality",
        r#"Largest video height to download; 0 picks the highest available."#,
    ),
    (
        "format",
        r#"File type used when the media downloader converts or saves a download."#,
    ),
    (
        "siteZoom",
        r#"Zoom for this site only; leave it empty to use the browser default."#,
    ),
    (
        "proxy",
        r#"HTTP or SOCKS5 address that proxy windows send their web traffic through."#,
    ),
    (
        "feeds",
        r#"One HTTPS blocklist address per line; lists refresh daily while you browse."#,
    ),
    (
        "readRate",
        r#"How fast the reader speaks, from slower (left) to faster (right)."#,
    ),
    (
        "a:defaults",
        r#"Resets the settings on this page to their defaults; nothing is saved until you press Apply."#,
    ),
    (
        "a:wall",
        r#"Pick one or more image files to use as the new-tab wallpaper."#,
    ),
    (
        "a:removeWall",
        r#"Removes all saved wallpapers from the new-tab page."#,
    ),
    (
        "a:lock",
        r#"Locks this Project-X session until you unlock it with your vault."#,
    ),
    (
        "a:privacy",
        r#"Turns blocking off or back on for the current site only."#,
    ),
    (
        "a:cookies",
        r#"Deletes the cookies stored for the current site."#,
    ),
    (
        "o:ram",
        r#"Above the cap, the oldest inactive tabs sleep and memory is trimmed."#,
    ),
    (
        "o:cpu",
        r#"Caps the CPU use of web content processes with a Windows Job Object, or lowers their priority where that is unavailable."#,
    ),
    (
        "o:net",
        r#"Throttles network speed on every tab with DevTools throttling."#,
    ),
];

/// The hint for a key, or None when the setting has no hint.
pub fn hint(key: &str) -> Option<&'static str> {
    HINTS.iter().find(|(k, _)| *k == key).map(|(_, v)| *v)
}

/// JSON string literal. < and the two line separators are escaped so the result is safe inside an inline script.
fn json_str(s: &str, out: &mut String) {
    out.push('"');
    for c in s.chars() {
        match c {
            '"' => out.push_str("\\\""),
            '\\' => out.push_str("\\\\"),
            '\n' => out.push_str("\\n"),
            '\r' => out.push_str("\\r"),
            '\t' => out.push_str("\\t"),
            '<' | '\u{2028}' | '\u{2029}' => out.push_str(&format!("\\u{:04x}", c as u32)),
            c if (c as u32) < 0x20 => out.push_str(&format!("\\u{:04x}", c as u32)),
            c => out.push(c),
        }
    }
    out.push('"');
}

/// Every hint as one JSON object {"key":"text",...}, in table order.
pub fn hints_json() -> String {
    let mut s = String::from("{");
    for (i, (k, v)) in HINTS.iter().enumerate() {
        if i > 0 {
            s.push(',');
        }
        json_str(k, &mut s);
        s.push(':');
        json_str(v, &mut s);
    }
    s.push('}');
    s
}

/// The hint text for a key, or NULL when there is none.
///
/// # Safety
/// Key must be null or null-terminated UTF-8. Free the result with px_string_free.
#[no_mangle]
pub unsafe extern "C" fn px_hint(key: *const c_char) -> *mut c_char {
    out_string(hint(text(key)).map(str::to_string))
}

/// All hints as one JSON object. Safe to paste into an inline script.
#[no_mangle]
pub extern "C" fn px_hints_json() -> *mut c_char {
    out_string(Some(hints_json()))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn known_keys_return_their_text() {
        assert_eq!(hint("rgb"), Some("Draws a moving rainbow trim around the window edge and overrides the lighting choices below."));
        assert_eq!(
            hint("o:net"),
            Some("Throttles network speed on every tab with DevTools throttling.")
        );
        assert_eq!(
            hint("a:lock"),
            Some("Locks this Project-X session until you unlock it with your vault.")
        );
    }

    #[test]
    fn missing_keys_have_no_hint() {
        assert_eq!(hint(""), None);
        assert_eq!(hint("RGB"), None);
        assert_eq!(hint("enableMotion"), None);
        assert_eq!(hint("a:"), None);
    }

    #[test]
    fn keys_are_unique_and_text_is_one_plain_sentence() {
        for (i, (k, v)) in HINTS.iter().enumerate() {
            assert!(!k.is_empty() && !v.is_empty());
            assert!(v.ends_with('.'), "{k}");
            assert!(
                !v.contains('\n') && !v.contains('"') && !v.contains('<'),
                "{k}"
            );
            assert!(HINTS[..i].iter().all(|(o, _)| o != k), "duplicate {k}");
        }
        assert!(HINTS.iter().any(|(k, _)| k.starts_with("a:")));
        assert!(HINTS.iter().any(|(k, _)| k.starts_with("o:")));
    }

    #[test]
    fn json_escapes_for_inline_scripts() {
        let mut s = String::new();
        json_str("a\"b\\c\nd</script>\u{2028}", &mut s);
        assert_eq!(s, r#""a\"b\\c\nd\u003c/script>\u2028""#);
    }

    #[test]
    fn json_object_has_every_entry_in_order() {
        let j = hints_json();
        assert!(j.starts_with("{\"rgb\":\"Draws"));
        assert!(j.ends_with("DevTools throttling.\"}"));
        assert_eq!(j.matches("\":\"").count(), HINTS.len());
        let mut at = 0;
        for (k, _) in HINTS {
            let found = j[at..].find(&format!("\"{k}\":\"")).expect(k);
            at += found;
        }
    }

    #[test]
    fn exports_round_trip_and_guard_null() {
        use std::ffi::{CStr, CString};
        unsafe {
            let k = CString::new("fps").unwrap();
            let p = px_hint(k.as_ptr());
            assert_eq!(CStr::from_ptr(p).to_str().unwrap(), hint("fps").unwrap());
            drop(CString::from_raw(p));
            let none = CString::new("nope").unwrap();
            assert!(px_hint(none.as_ptr()).is_null());
            assert!(px_hint(std::ptr::null()).is_null());
            let p = px_hints_json();
            assert_eq!(CStr::from_ptr(p).to_str().unwrap(), hints_json());
            drop(CString::from_raw(p));
        }
    }
}
