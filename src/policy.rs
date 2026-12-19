//! Browser policy that predates the feature waves: permission keys, search templates, download names and
//! folders, cookie scoping, filter-list parsing, Have I Been Pwned replies, MCP client labels and
//! destinations, and session recovery rules.
use crate::{flag, helpers::escape_data, out_string, text};
use std::ffi::c_char;
use std::net::Ipv4Addr;

fn utf16_len(s: &str) -> usize {
    s.encode_utf16().count()
}

// ----- Site permissions -----

/// Older WebView2 runtimes reported "MidiSystemExclusive". Saved decisions migrate to the current name.
pub fn permission_key(key: &str) -> String {
    if key.ends_with(" \u{2022} MidiSystemExclusive") {
        format!("{key}Messages")
    } else {
        key.to_string()
    }
}

// ----- Search -----

/// A custom search template: HTTPS, no whitespace or backslash, and exactly one %s after the host.
/// The caller still parses the finished address with the Windows URI parser.
pub fn search_template_ok(url: &str) -> bool {
    let b = url.as_bytes();
    if b.len() < 8
        || !b[..8].eq_ignore_ascii_case(b"https://")
        || url.chars().any(char::is_whitespace)
        || url.contains('\\')
    {
        return false;
    }
    let (Some(index), Some(last)) = (url.find("%s"), url.rfind("%s")) else {
        return false;
    };
    let Some(boundary) = url[8..].find(['/', '?', '#']).map(|i| i + 8) else {
        return false;
    };
    index == last && index > boundary
}

/// The template with %s replaced by the escaped query.
pub fn search_url(template: &str, query: &str) -> String {
    template.replace("%s", &escape_data(query))
}

// ----- Downloads -----

fn invalid_file_char(c: u16) -> bool {
    // Path.GetInvalidFileNameChars on Windows plus every control character.
    c < 0x20
        || (0x7f..=0x9f).contains(&c)
        || matches!(
            c,
            0x22 | 0x2a | 0x2f | 0x3a | 0x3c | 0x3e | 0x3f | 0x5c | 0x7c
        )
}

/// A file name Windows accepts: invalid and control characters removed, no trailing dots or spaces, at most
/// 150 UTF-16 characters with a short extension kept, and "download" when nothing is left.
pub fn safe_name(name: &str) -> String {
    let kept: Vec<u16> = name
        .encode_utf16()
        .filter(|&c| !invalid_file_char(c))
        .collect();
    let kept = String::from_utf16_lossy(&kept);
    let clean = kept.trim().trim_end_matches(['.', ' ']);
    let units: Vec<u16> = clean.encode_utf16().collect();
    if units.is_empty() {
        return "download".to_string();
    }
    if units.len() <= 150 {
        return clean.to_string();
    }
    let mut ext: &[u16] = match units.iter().rposition(|&c| c == b'.' as u16) {
        Some(i) => &units[i..],
        None => &[],
    };
    if ext.len() > 20 {
        ext = &[];
    }
    let mut out = units[..150 - ext.len()].to_vec();
    out.extend_from_slice(ext);
    String::from_utf16_lossy(&out)
}

/// A download folder on a local drive (C:\ or C:/) that exists. Network, device and mapped-drive paths never reach the disk.
pub fn local_folder(path: &str) -> bool {
    let b = path.as_bytes();
    b.len() >= 3
        && b[0].is_ascii_alphabetic()
        && b[1] == b':'
        && (b[2] == b'/' || b[2] == b'\\')
        && !path.chars().any(char::is_control)
        && std::fs::metadata(path).is_ok_and(|m| m.is_dir())
        && storage_local(path)
}

/// Mapped drives, SUBST drives onto shares and junctions or redirected folders that lead to a share are remote.
#[cfg(windows)]
fn storage_local(path: &str) -> bool {
    crate::storage::local_storage(path)
}

#[cfg(not(windows))]
fn storage_local(_path: &str) -> bool {
    false
}

// ----- Cookies -----

/// Whether a cookie set for domain applies to host: an exact host cookie, or a .domain cookie on the
/// domain or any subdomain.
pub fn cookie_matches(host: &str, domain: &str) -> bool {
    let h = host.to_lowercase();
    let d = domain.to_lowercase();
    h == d.trim_start_matches('.') || (d.starts_with('.') && h.ends_with(&d))
}

// ----- Filter lists -----

fn dns_name(host: &str) -> bool {
    if host.parse::<Ipv4Addr>().is_ok() {
        return false;
    }
    let body = host.strip_suffix('.').unwrap_or(host);
    !body.is_empty() && body.split('.').all(|label| (1..=63).contains(&label.len()))
}

/// Blocked domains from an Adblock (||host^) or hosts-file (0.0.0.0 host) list, in order, lowercased and
/// without a trailing dot. Comments, exceptions (@@), cosmetic rules and anything that is not a plain
/// dotted DNS name are skipped.
pub fn filter_domains(data: &str) -> Vec<String> {
    let mut out = Vec::new();
    for raw in data.split(['\r', '\n']) {
        let line = raw.trim();
        if line.is_empty() || utf16_len(line) > 1024 || line.starts_with(['#', '!', '[', '@']) {
            continue;
        }
        let host = if line.starts_with("||") && line.ends_with('^') && line.len() >= 3 {
            &line[2..line.len() - 1]
        } else {
            let parts: Vec<&str> = line.split_whitespace().collect();
            if matches!(parts[0], "0.0.0.0" | "127.0.0.1" | "::" | "::1") {
                match parts.get(1) {
                    Some(h) => h,
                    None => continue,
                }
            } else if parts.len() != 1 {
                continue;
            } else {
                line
            }
        };
        if host.len() <= 253
            && host.contains('.')
            && host
                .bytes()
                .all(|c| c.is_ascii_alphanumeric() || c == b'-' || c == b'.')
            && dns_name(host)
        {
            out.push(host.trim_end_matches('.').to_ascii_lowercase());
        }
    }
    out
}

// ----- Have I Been Pwned -----

/// The count for a SHA-1 suffix in a range reply ("SUFFIX:COUNT" rows), or 0.
pub fn breach_count(suffix: &str, body: &str) -> i32 {
    for row in body.split('\n') {
        let parts: Vec<&str> = row.trim().split(':').collect();
        if parts.len() == 2 && parts[0].eq_ignore_ascii_case(suffix) {
            if let Ok(hits) = parts[1].trim().parse::<i32>() {
                return hits;
            }
        }
    }
    0
}

// ----- MCP -----

/// A self-reported MCP client name reduced to 48 safe characters, or "Unknown".
pub fn client_label(name: &str) -> String {
    let label: String = name
        .chars()
        .filter(|c| c.is_ascii_alphanumeric() || matches!(c, '-' | '_' | ' ' | '.'))
        .take(48)
        .collect();
    if label.trim().is_empty() {
        "Unknown".to_string()
    } else {
        label
    }
}

const PRIVATE_SUFFIXES: &[&str] = &[
    ".local",
    ".internal",
    ".lan",
    ".localhost",
    ".home",
    ".home.arpa",
    ".localdomain",
];

/// A dotted public host name. Local network names (.local, .lan, .home.arpa and similar) are refused.
/// The caller also requires a DNS (not IP) host that is not loopback.
pub fn public_host(host: &str) -> bool {
    let h = host.trim_end_matches('.').to_lowercase();
    h.contains('.') && !PRIVATE_SUFFIXES.iter().any(|s| h.ends_with(s))
}

// ----- Sessions -----

/// Crash recovery never restores private windows or Lockdown and Hardened sessions.
pub fn can_recover(private_window: bool, mode: &str) -> bool {
    !private_window && mode != "Lockdown" && mode != "Hardened"
}

// ----- FFI -----

/// # Safety
/// Input must be null or null-terminated UTF-8. Free the result with px_string_free.
#[no_mangle]
pub unsafe extern "C" fn px_permission_key(key: *const c_char) -> *mut c_char {
    out_string(Some(permission_key(text(key))))
}
/// # Safety
/// Input must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_search_template_ok(url: *const c_char) -> i32 {
    flag(search_template_ok(text(url)))
}
/// # Safety
/// Inputs must be null or null-terminated UTF-8. Free the result with px_string_free.
#[no_mangle]
pub unsafe extern "C" fn px_search_url(
    template: *const c_char,
    query: *const c_char,
) -> *mut c_char {
    out_string(Some(search_url(text(template), text(query))))
}
/// # Safety
/// Input must be null or null-terminated UTF-8. Free the result with px_string_free.
#[no_mangle]
pub unsafe extern "C" fn px_safe_name(name: *const c_char) -> *mut c_char {
    out_string(Some(safe_name(text(name))))
}
/// # Safety
/// Input must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_local_folder(path: *const c_char) -> i32 {
    flag(local_folder(text(path)))
}
/// # Safety
/// Inputs must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_cookie_matches(host: *const c_char, domain: *const c_char) -> i32 {
    flag(cookie_matches(text(host), text(domain)))
}
/// # Safety
/// Input must be null or null-terminated UTF-8. Returns the domains one per line; free with px_string_free.
#[no_mangle]
pub unsafe extern "C" fn px_filter_domains(data: *const c_char) -> *mut c_char {
    out_string(Some(filter_domains(text(data)).join("\n")))
}
/// # Safety
/// Inputs must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_breach_count(suffix: *const c_char, body: *const c_char) -> i32 {
    breach_count(text(suffix), text(body))
}
/// # Safety
/// Input must be null or null-terminated UTF-8. Free the result with px_string_free.
#[no_mangle]
pub unsafe extern "C" fn px_client_label(name: *const c_char) -> *mut c_char {
    out_string(Some(client_label(text(name))))
}
/// # Safety
/// Input must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_public_host(host: *const c_char) -> i32 {
    flag(public_host(text(host)))
}
/// # Safety
/// Mode must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_can_recover(private_window: i32, mode: *const c_char) -> i32 {
    flag(can_recover(private_window != 0, text(mode)))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn midi_permission_migrates() {
        assert_eq!(
            permission_key("https://a.test \u{2022} MidiSystemExclusive"),
            "https://a.test \u{2022} MidiSystemExclusiveMessages"
        );
        assert_eq!(
            permission_key("https://a.test \u{2022} Camera"),
            "https://a.test \u{2022} Camera"
        );
        assert_eq!(
            permission_key("https://a.test \u{2022} MidiSystemExclusiveMessages"),
            "https://a.test \u{2022} MidiSystemExclusiveMessages"
        );
    }
    #[test]
    fn search_templates() {
        assert!(search_template_ok("https://example.org/search?q=%s"));
        assert!(search_template_ok("HTTPS://example.org/?q=%s&x=1"));
        for bad in [
            "http://example.org/?q=%s",
            "https://example.org/?q=%s&r=%s",
            "https://ex%s.org/?q=",
            "https://example.org/?q=",
            "https://example.org/ ?q=%s",
            "https://example.org\\?q=%s",
            "https://%s",
            "https://example.org%s",
            "",
            "https:/",
        ] {
            assert!(!search_template_ok(bad), "{bad}");
        }
        assert_eq!(
            search_url("https://example.org/search?q=%s", "a & b"),
            "https://example.org/search?q=a%20%26%20b"
        );
        assert_eq!(
            search_url("https://duckduckgo.com/?q=%s", "test a&b"),
            "https://duckduckgo.com/?q=test%20a%26b"
        );
        assert_eq!(
            search_url("https://x.test/?q=%s", "ü/#"),
            "https://x.test/?q=%C3%BC%2F%23"
        );
    }
    #[test]
    fn download_names() {
        assert_eq!(safe_name("a<b>:c?.txt"), "abc.txt");
        assert_eq!(safe_name("..."), "download");
        assert_eq!(safe_name(""), "download");
        assert_eq!(safe_name("  report .pdf. . "), "report .pdf");
        assert_eq!(safe_name("a\u{1}b\u{85}c|d*e\"f/g\\h.zip"), "abcdefgh.zip");
        let long = safe_name(&format!("{}.zip", "x".repeat(300)));
        assert_eq!(long.encode_utf16().count(), 150);
        assert!(long.ends_with(".zip"));
        let odd = safe_name(&format!("{}.{}", "x".repeat(300), "y".repeat(30)));
        assert_eq!(odd, "x".repeat(150));
        assert_eq!(safe_name(&"ü".repeat(200)).encode_utf16().count(), 150);
    }
    #[test]
    fn download_folders() {
        for bad in [
            r"\\server\share",
            "//server/share",
            r"\\?\UNC\server\share",
            "C:",
            "relative",
            "",
            "C:\\definitely\\missing\\px-wave6",
        ] {
            assert!(!local_folder(bad), "{bad}");
        }
    }
    #[cfg(windows)]
    #[test]
    fn existing_download_folder() {
        let dir = std::env::temp_dir();
        assert!(local_folder(&dir.to_string_lossy()));
        let file = dir.join(format!("px-wave6-{}.txt", std::process::id()));
        std::fs::write(&file, "x").unwrap();
        assert!(!local_folder(&file.to_string_lossy()));
        std::fs::remove_file(&file).unwrap();
    }
    #[test]
    fn cookie_scope() {
        assert!(cookie_matches("example.org", "example.org"));
        assert!(cookie_matches("www.example.org", ".example.org"));
        assert!(cookie_matches("example.org", ".example.org"));
        assert!(cookie_matches("WWW.Example.org", ".EXAMPLE.org"));
        assert!(!cookie_matches("www.example.org", "example.org"));
        assert!(!cookie_matches("badexample.org", ".example.org"));
        assert!(!cookie_matches("example.org", ".other.org"));
    }
    #[test]
    fn filter_list_domains() {
        assert_eq!(
            filter_domains("||tracker.test^\n0.0.0.0 blocked.test\n@@||exclude.test^\n! comment"),
            ["tracker.test", "blocked.test"]
        );
        assert_eq!(
            filter_domains("# hosts\r\n127.0.0.1 A.Example.COM.\r\n::1 localhost\r\n0.0.0.0\r\nplain.test\r\ntwo words.test\r\n[Adblock]\r\n||bad^$third-party\r\n1.2.3.4\r\n||x..y^\r\n||-ok.test^\r\n##.ad\r\nunder_score.test\r\nsingle"),
            ["a.example.com", "plain.test", "-ok.test"]
        );
        assert!(filter_domains(&format!("||{}.test^", "a".repeat(1100))).is_empty());
        assert!(filter_domains(&format!("{}.test", "a".repeat(64))).is_empty());
        assert!(filter_domains("||^\n|| ^\n").is_empty());
    }
    #[test]
    fn breach_replies() {
        assert_eq!(breach_count("abcd", "CDEF:8\nABCD:17\n"), 17);
        assert_eq!(breach_count("ABCD", "abcd:3\r\n"), 3);
        assert_eq!(breach_count("abcd", "ABCD:x\nABCD:9"), 9);
        assert_eq!(breach_count("abcd", "ABCD:1:2\nEFGH:4"), 0);
        assert_eq!(breach_count("abcd", ""), 0);
    }
    #[test]
    fn mcp_labels_and_destinations() {
        assert_eq!(client_label("Claude Desktop 1.2"), "Claude Desktop 1.2");
        assert_eq!(client_label("<x>evil;y"), "xevily");
        assert_eq!(client_label("   "), "Unknown");
        assert_eq!(client_label("\u{202e}\u{1}"), "Unknown");
        assert_eq!(client_label(&"a".repeat(60)).len(), 48);
        assert!(public_host("example.org") && public_host("Example.ORG."));
        for h in [
            "localhost",
            "router.local",
            "nas.lan",
            "x.home.arpa",
            "a.internal",
            "b.localhost",
            "c.localdomain",
            "printer.home",
            "",
        ] {
            assert!(!public_host(h), "{h}");
        }
    }
    #[test]
    fn recovery_modes() {
        assert!(can_recover(false, "Standard"));
        assert!(
            !can_recover(false, "Hardened")
                && !can_recover(false, "Lockdown")
                && !can_recover(true, "Standard")
        );
    }
}
