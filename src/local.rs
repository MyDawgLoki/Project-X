//! Local .htm, .html, .pdf and .webp documents: validation, normalization and canonical file:/// addresses.
//! Only rooted drive paths (C:\...) and host-less file:/// URLs are accepted. UNC shares, file://server/,
//! device paths (\\?\, \\.\), alternate data streams, reserved device names, folders and every other file
//! type are refused. Nothing here follows a path the user did not name.
use crate::{flag, out_string, text};
use std::ffi::c_char;

pub const LOCAL_TYPES: [&str; 4] = [".htm", ".html", ".pdf", ".webp"];
const MAX_INPUT: usize = 4096;

fn has_control(s: &str) -> bool {
    s.chars().any(char::is_control)
}

fn starts_ci(s: &str, prefix: &str) -> bool {
    s.get(..prefix.len())
        .is_some_and(|head| head.eq_ignore_ascii_case(prefix))
}

/// C:\ followed by anything without another colon (alternate data streams and device syntax).
pub fn drive_path(p: &str) -> bool {
    let b = p.as_bytes();
    b.len() >= 3
        && b[0].is_ascii_alphabetic()
        && b[1] == b':'
        && b[2] == b'\\'
        && !p[2..].contains(':')
}

/// Case-insensitive extension allowlist, read from the final path segment only.
pub fn local_type(p: &str) -> bool {
    let name = p.rsplit(['\\', '/']).next().unwrap_or("");
    match name.rfind('.') {
        Some(i) => LOCAL_TYPES.contains(&name[i..].to_ascii_lowercase().as_str()),
        None => false,
    }
}

/// CON, PRN, AUX, NUL, COM0-9, LPT0-9 and the console names open devices on Windows, whatever the extension.
fn reserved(segment: &str) -> bool {
    let stem = segment
        .split('.')
        .next()
        .unwrap_or("")
        .trim_end_matches(' ')
        .to_ascii_uppercase();
    matches!(
        stem.as_str(),
        "CON" | "PRN" | "AUX" | "NUL" | "CONIN$" | "CONOUT$"
    ) || (stem.len() == 4
        && (stem.starts_with("COM") || stem.starts_with("LPT"))
        && stem.as_bytes()[3].is_ascii_digit())
}

/// Lexical equivalent of GetFullPathName for a rooted drive path: collapses separators, "." and "..".
/// Segments Windows would silently rewrite (trailing dots or spaces), wildcards and device names are refused
/// instead of being guessed at.
pub fn full_path(path: &str) -> Option<String> {
    if !drive_path(path) || path.ends_with('\\') {
        return None;
    }
    let (drive, rest) = path.split_at(2);
    let mut parts: Vec<&str> = Vec::new();
    for segment in rest.split('\\') {
        match segment {
            "" | "." => {}
            ".." => {
                parts.pop();
            }
            s => {
                if s.ends_with('.')
                    || s.ends_with(' ')
                    || s.contains(['<', '>', '"', '|', '?', '*', '/'])
                    || reserved(s)
                {
                    return None;
                }
                parts.push(s);
            }
        }
    }
    if parts.is_empty() {
        return None;
    }
    let full = format!("{drive}\\{}", parts.join("\\"));
    (full.len() < 32_000).then_some(full)
}

fn hex(b: u8) -> Option<u8> {
    match b {
        b'0'..=b'9' => Some(b - b'0'),
        b'a'..=b'f' => Some(b - b'a' + 10),
        b'A'..=b'F' => Some(b - b'A' + 10),
        _ => None,
    }
}

/// Strict percent-decoding. A stray % or invalid UTF-8 refuses the address.
pub fn percent_decode(s: &str) -> Option<String> {
    let bytes = s.as_bytes();
    let mut out = Vec::with_capacity(bytes.len());
    let mut i = 0;
    while i < bytes.len() {
        if bytes[i] == b'%' {
            let hi = hex(*bytes.get(i + 1)?)?;
            let lo = hex(*bytes.get(i + 2)?)?;
            out.push(hi << 4 | lo);
            i += 3;
        } else {
            out.push(bytes[i]);
            i += 1;
        }
    }
    String::from_utf8(out).ok()
}

/// The drive path of a host-less file:/// URL, normalized. Never touches the disk.
pub fn url_path(url: &str) -> Option<String> {
    if !starts_ci(url, "file:///") || url.as_bytes().get(8) == Some(&b'/') || has_control(url) {
        return None;
    }
    let rest = url[8..].split(['?', '#']).next().unwrap_or("");
    let decoded = percent_decode(rest)?;
    if has_control(&decoded) {
        return None;
    }
    let path = decoded.replace('/', "\\");
    if path.starts_with("\\\\") {
        return None;
    }
    full_path(&path)
}

/// The normalized drive path a user typed, dropped or launched, or None. Never touches the disk.
pub fn local_path(input: &str) -> Option<String> {
    if input.trim().is_empty() || input.encode_utf16().count() > MAX_INPUT || has_control(input) {
        return None;
    }
    let t = input.trim().trim_matches('"');
    if starts_ci(t, "file:") {
        return url_path(t).filter(|p| local_type(p));
    }
    if t.starts_with("\\\\") || t.starts_with("//") {
        return None;
    }
    let path = t.replace('/', "\\");
    if path.starts_with("\\\\") {
        return None;
    }
    full_path(&path).filter(|p| local_type(p))
}

/// The file:/// address of a drive path, escaped the way the Windows URI parser writes it.
pub fn file_uri(full: &str) -> String {
    let mut s = String::from("file:///");
    for b in full.replace('\\', "/").bytes() {
        if b.is_ascii_alphanumeric() || b"-._~/:!$&'()*+,;=@[]".contains(&b) {
            s.push(b as char);
        } else {
            s.push_str(&format!("%{b:02X}"));
        }
    }
    s
}

fn is_file(full: &str) -> bool {
    std::fs::metadata(full).is_ok_and(|m| m.is_file())
}

/// An existing file on local storage. Mapped drives, SUBST drives onto shares and junctions or redirected
/// folders that lead to a share are not local (src/storage.rs).
fn local_document(full: &str) -> bool {
    is_file(full) && storage_local(full)
}

#[cfg(windows)]
fn storage_local(full: &str) -> bool {
    crate::storage::local_storage(full)
}

#[cfg(not(windows))]
fn storage_local(_full: &str) -> bool {
    false
}

/// The file:/// address of an existing local document, or None.
pub fn local_file(input: &str) -> Option<String> {
    local_path(input)
        .filter(|p| local_document(p))
        .map(|p| file_uri(&p))
}

pub fn local_url(url: &str) -> bool {
    url_path(url).is_some_and(|p| local_type(&p))
}

pub fn same_local(a: &str, b: &str) -> bool {
    match (url_path(a), url_path(b)) {
        (Some(x), Some(y)) => {
            local_type(&x) && local_type(&y) && x.to_lowercase() == y.to_lowercase()
        }
        _ => false,
    }
}

/// Text in the address bar that names a local file (drive path, UNC path or file: URL).
pub fn looks_local(t: &str) -> bool {
    let b = t.as_bytes();
    starts_ci(t, "file:")
        || t.starts_with("\\\\")
        || (b.len() >= 3
            && b[0].is_ascii_alphabetic()
            && b[1] == b':'
            && (b[2] == b'\\' || b[2] == b'/'))
}

pub fn local_title(url: &str) -> Option<String> {
    url_path(url).and_then(|p| p.rsplit('\\').next().map(str::to_string))
}

pub const NAV_USER: u32 = 1;
pub const NAV_REDIRECT: u32 = 2;
pub const NAV_HISTORY: u32 = 4;

/// Whether a tab may navigate to a file:/// target. Redirects never qualify; a one-shot target set by a
/// Project-X user action does; back/forward/reload revisit the tab's own history; and a click inside a local
/// document may open another local document. Web pages can never send a tab to file://.
pub fn local_navigation(current: &str, expected: &str, target: &str, flags: u32) -> bool {
    if flags & NAV_REDIRECT != 0 || !local_url(target) || local_file(target).is_none() {
        return false;
    }
    if !expected.is_empty() && same_local(expected, target) {
        return true;
    }
    if flags & NAV_HISTORY != 0 {
        return true;
    }
    flags & NAV_USER != 0 && local_url(current)
}

/// # Safety
/// Input must be null or null-terminated UTF-8. Free the result with px_string_free.
#[no_mangle]
pub unsafe extern "C" fn px_local_file(input: *const c_char) -> *mut c_char {
    out_string(local_file(text(input)))
}
/// # Safety
/// Url must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_local_url(url: *const c_char) -> i32 {
    flag(local_url(text(url)))
}
/// # Safety
/// Both inputs must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_same_local(a: *const c_char, b: *const c_char) -> i32 {
    flag(same_local(text(a), text(b)))
}
/// # Safety
/// Input must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_looks_local(input: *const c_char) -> i32 {
    flag(looks_local(text(input)))
}
/// # Safety
/// Url must be null or null-terminated UTF-8. Free the result with px_string_free.
#[no_mangle]
pub unsafe extern "C" fn px_local_title(url: *const c_char) -> *mut c_char {
    out_string(local_title(text(url)))
}
/// # Safety
/// All inputs must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_local_navigation(
    current: *const c_char,
    expected: *const c_char,
    target: *const c_char,
    flags: u32,
) -> i32 {
    flag(local_navigation(
        text(current),
        text(expected),
        text(target),
        flags,
    ))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn drive_paths() {
        assert!(drive_path(r"C:\Docs\a.html"));
        assert!(drive_path(r"z:\a"));
        assert!(!drive_path(r"C:a.html"));
        assert!(!drive_path(r"C:\a.html:stream"));
        assert!(!drive_path(r"\\server\share\a.html"));
        assert!(!drive_path("1:\\a.html"));
        assert!(!drive_path(""));
    }
    #[test]
    fn extension_allowlist() {
        for ok in [
            r"C:\a.htm",
            r"C:\a.HTML",
            r"C:\x\b.Pdf",
            r"C:\c.webp",
            r"C:\d.e.html",
        ] {
            assert!(local_type(ok), "{ok}");
        }
        for bad in [
            r"C:\a.exe",
            r"C:\a.txt",
            r"C:\a.html.exe",
            r"C:\html",
            r"C:\a.html.",
            r"C:\x.html\y",
            r"C:\a.svg",
        ] {
            assert!(!local_type(bad), "{bad}");
        }
    }
    #[test]
    fn normalizes_like_get_full_path() {
        assert_eq!(
            full_path(r"C:\a\.\b\..\c.html").as_deref(),
            Some(r"C:\a\c.html")
        );
        assert_eq!(full_path(r"C:\a\\\b.pdf").as_deref(), Some(r"C:\a\b.pdf"));
        assert_eq!(full_path(r"C:\..\..\b.pdf").as_deref(), Some(r"C:\b.pdf"));
        assert_eq!(
            full_path(r"C:\local docs\page one.html").as_deref(),
            Some(r"C:\local docs\page one.html")
        );
        assert_eq!(full_path(r"C:\"), None);
        assert_eq!(full_path(r"C:\a\"), None);
    }
    #[test]
    fn refuses_rewritten_and_device_segments() {
        for bad in [
            r"C:\a.html.",
            r"C:\a.html ",
            r"C:\dir.\a.html",
            r"C:\x\CON.html",
            r"C:\x\nul",
            r"C:\com1.pdf",
            r"C:\LPT9.webp",
            r"C:\conout$.html",
            r"C:\a*.html",
            r"C:\a?.html",
            r"C:\a|b.html",
            r"C:\a<b.html",
        ] {
            assert_eq!(full_path(bad), None, "{bad}");
        }
        assert!(full_path(r"C:\console.html").is_some());
        assert!(full_path(r"C:\com10.html").is_some());
    }
    #[test]
    fn rejects_shares_devices_and_streams() {
        for bad in [
            r"\\server\share\page.html",
            r"\\?\C:\a.html",
            r"\\.\C:\a.html",
            "//server/share/page.html",
            "file://server/share/page.html",
            "file:////server/share/page.html",
            "file://localhost/C:/a.html",
            "FILE://server/a.html",
            "file:///%5C%5Cserver/share/a.html",
            "file:////%3F/C:/a.html",
            r"C:\a.html:stream",
            r"C:\a.html::$DATA",
            "file:///C:/a.html:x",
            r"relative\page.html",
            "page.html",
            "https://example.org/page.html",
            "javascript:alert(1)",
            "",
            "   ",
            "C:\\a.html\n",
            "C:\\a\u{0}.html",
            "file:///C:/a%00.html",
            "file:///C:/a%0A.html",
            "file:///C:/bad%zz.html",
            "file:///C:/bad%.html",
            "file:C:/a.html",
            "/\\server\\a.html",
            r"C:\a.exe",
            r"C:\docs",
        ] {
            assert_eq!(local_path(bad), None, "{bad:?}");
        }
        assert_eq!(local_path(&format!("{}.html", "a".repeat(5000))), None);
    }
    #[test]
    fn accepts_paths_urls_and_quotes() {
        let want = Some(r"C:\local docs\page one.html".to_string());
        assert_eq!(local_path(r"C:\local docs\page one.html"), want);
        assert_eq!(local_path(r#""C:\local docs\page one.html""#), want);
        assert_eq!(local_path("  C:/local docs/page one.html  "), want);
        assert_eq!(local_path("file:///C:/local%20docs/page%20one.html"), want);
        assert_eq!(local_path("FILE:///C:/local docs/page one.html#frag"), want);
        assert_eq!(
            local_path("file:///C:/x/../local%20docs/page%20one.html?q=1"),
            want
        );
        assert_eq!(
            local_path(r"D:\Ünïcode\ß.PDF").as_deref(),
            Some(r"D:\Ünïcode\ß.PDF")
        );
    }
    #[test]
    fn canonical_uri() {
        assert_eq!(
            file_uri(r"C:\local docs\page one.html"),
            "file:///C:/local%20docs/page%20one.html"
        );
        assert_eq!(file_uri(r"C:\a#b%c.pdf"), "file:///C:/a%23b%25c.pdf");
        assert_eq!(file_uri(r"C:\ü.html"), "file:///C:/%C3%BC.html");
        assert_eq!(
            file_uri("C:\\a{b}^\u{60}.html"),
            "file:///C:/a%7Bb%7D%5E%60.html"
        );
        assert_eq!(file_uri(r"C:\a(1)[2]~'.html"), "file:///C:/a(1)[2]~'.html");
        // The canonical address parses back to the same path.
        for p in [
            r"C:\local docs\page one.html",
            r"C:\a#b%c.pdf",
            r"D:\Ünïcode\ß.webp",
        ] {
            assert_eq!(url_path(&file_uri(p)).as_deref(), Some(p));
        }
    }
    #[test]
    fn local_urls() {
        assert!(local_url("file:///C:/Docs/a.pdf"));
        assert!(local_url("file:///C:/Docs/a.WEBP"));
        assert!(!local_url("file://server/share/a.pdf"));
        assert!(!local_url("file:///C:/Docs/a.exe"));
        assert!(!local_url("https://example.org/a.pdf"));
        assert!(!local_url(""));
        assert!(same_local(
            "file:///C:/Docs/A.pdf",
            "FILE:///c:/docs/a%2Epdf"
        ));
        assert!(!same_local(
            "file:///C:/Docs/a.pdf",
            "file:///C:/Docs/b.pdf"
        ));
        assert!(!same_local(
            "file:///C:/Docs/a.exe",
            "file:///C:/Docs/a.exe"
        ));
    }
    #[test]
    fn address_bar_detection() {
        assert!(
            looks_local(r"C:\x.pdf")
                && looks_local("c:/x.pdf")
                && looks_local(r"\\server\x")
                && looks_local("File:///C:/x")
        );
        assert!(
            !looks_local("example.org")
                && !looks_local("https://x.test")
                && !looks_local("c:")
                && !looks_local("")
        );
    }
    #[test]
    fn titles() {
        assert_eq!(
            local_title("file:///C:/Docs/page%20one.html").as_deref(),
            Some("page one.html")
        );
        assert_eq!(local_title("https://example.org/a"), None);
    }
    #[test]
    fn missing_files_and_folders_refused() {
        assert_eq!(
            local_file(r"C:\definitely\missing\px-wave5-none.html"),
            None
        );
        let dir = std::env::temp_dir().join("px-wave5-dir.html");
        let _ = std::fs::create_dir_all(&dir);
        assert_eq!(local_file(&dir.to_string_lossy()), None);
        let _ = std::fs::remove_dir(&dir);
    }
    #[cfg(windows)]
    #[test]
    fn existing_documents_open() {
        let dir = std::env::temp_dir().join(format!("px-wave5-local {}", std::process::id()));
        std::fs::create_dir_all(&dir).unwrap();
        let html = dir.join("page one.html");
        let exe = dir.join("tool.exe");
        std::fs::write(&html, "<title>x</title>").unwrap();
        std::fs::write(&exe, "MZ").unwrap();
        let path = html.to_string_lossy().to_string();
        let uri = local_file(&path).expect("html opens");
        assert!(uri.starts_with("file:///") && uri.ends_with("/page%20one.html"));
        assert_eq!(local_file(&uri).as_deref(), Some(uri.as_str()));
        assert_eq!(
            local_file(&format!("\"{path}\"")).as_deref(),
            Some(uri.as_str())
        );
        assert_eq!(local_file(&exe.to_string_lossy()), None);
        assert_eq!(local_file(&format!("{path}:stream")), None);
        assert_eq!(local_file(&format!(r"\\?\{path}")), None);
        assert!(local_navigation("https://news.test/", &uri, &uri, 0));
        assert!(!local_navigation(
            "https://news.test/",
            &uri,
            &uri,
            NAV_REDIRECT
        ));
        assert!(!local_navigation("https://news.test/", "", &uri, NAV_USER));
        assert!(local_navigation(&uri, "", &uri, NAV_USER));
        assert!(local_navigation("", "", &uri, NAV_HISTORY));
        std::fs::remove_dir_all(&dir).unwrap();
    }
    #[test]
    fn navigation_refuses_missing_targets() {
        let t = "file:///C:/definitely/missing/px.html";
        assert!(!local_navigation("", t, t, NAV_USER | NAV_HISTORY));
        assert!(!local_navigation(
            "",
            "",
            "file://server/share/a.html",
            NAV_USER | NAV_HISTORY
        ));
    }
}
