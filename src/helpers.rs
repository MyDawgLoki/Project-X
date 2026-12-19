//! Small policy helpers shared by the built-in extensions: extension popups, Archive.is, vault login
//! matching, text sanitizing, the Release Calendar, Open-Meteo request addresses and password-file headers.
use crate::{flag, out_string, text};
use std::ffi::c_char;
use std::net::IpAddr;

// ----- Unpacked extension popups -----

/// A manifest default_popup that stays inside its own extension: relative, no "..", no scheme, no backslash,
/// a plain path and an optional simple query.
pub fn popup_path(raw: &str) -> Option<String> {
    let p = raw.trim();
    if p.is_empty()
        || p.encode_utf16().count() > 200
        || p.starts_with('/')
        || p.contains("..")
        || p.contains(':')
        || p.contains('\\')
    {
        return None;
    }
    let (path, query) = match p.split_once('?') {
        Some((a, b)) => (a, Some(b)),
        None => (p, None),
    };
    let path_ok = !path.is_empty()
        && path
            .bytes()
            .all(|b| b.is_ascii_alphanumeric() || b"._/-".contains(&b));
    let query_ok = query.is_none_or(|q| {
        q.bytes()
            .all(|b| b.is_ascii_alphanumeric() || b"=&._-".contains(&b))
    });
    (path_ok && query_ok).then(|| p.to_string())
}

/// Chromium extension ids are 32 letters a-p.
pub fn extension_id(id: &str) -> bool {
    id.len() == 32 && id.bytes().all(|b| (b'a'..=b'p').contains(&b))
}

// ----- Archive.is -----

pub fn archive_host(host: &str) -> bool {
    let h = host.trim_end_matches('.').to_ascii_lowercase();
    matches!(
        h.as_str(),
        "archive.is"
            | "archive.ph"
            | "archive.today"
            | "archive.li"
            | "archive.md"
            | "archive.vn"
            | "archive.fo"
    )
}

// ----- Vault login matching -----

/// Registrable-domain suffixes with two labels, plus shared hosting domains whose subdomains belong to
/// unrelated owners. Logins never cross between different names under these.
pub const SHARED_SUFFIXES: &[&str] = &[
    "co.uk",
    "org.uk",
    "ac.uk",
    "gov.uk",
    "me.uk",
    "ltd.uk",
    "plc.uk",
    "net.uk",
    "sch.uk",
    "nhs.uk",
    "com.au",
    "net.au",
    "org.au",
    "edu.au",
    "gov.au",
    "co.nz",
    "org.nz",
    "net.nz",
    "govt.nz",
    "co.jp",
    "ne.jp",
    "or.jp",
    "ac.jp",
    "go.jp",
    "co.kr",
    "or.kr",
    "co.in",
    "net.in",
    "org.in",
    "gov.in",
    "ac.in",
    "co.za",
    "org.za",
    "gov.za",
    "com.br",
    "net.br",
    "org.br",
    "gov.br",
    "com.mx",
    "org.mx",
    "gob.mx",
    "com.ar",
    "com.co",
    "com.cn",
    "net.cn",
    "org.cn",
    "gov.cn",
    "com.hk",
    "com.tw",
    "com.sg",
    "com.my",
    "com.ph",
    "com.tr",
    "com.ua",
    "com.pl",
    "co.il",
    "org.il",
    "ac.il",
    "co.id",
    "or.id",
    "com.vn",
    "com.pk",
    "com.ng",
    "com.eg",
    "com.sa",
    "co.th",
    "in.th",
    "eu.com",
    "uk.com",
    "us.com",
    "github.io",
    "githubusercontent.com",
    "gitlab.io",
    "herokuapp.com",
    "vercel.app",
    "netlify.app",
    "pages.dev",
    "workers.dev",
    "web.app",
    "firebaseapp.com",
    "appspot.com",
    "azurewebsites.net",
    "azurestaticapps.net",
    "cloudfront.net",
    "blogspot.com",
    "onrender.com",
    "glitch.me",
    "fly.dev",
    "replit.app",
    "repl.co",
    "ngrok.io",
    "ngrok-free.app",
    "myshopify.com",
    "wordpress.com",
    "wixsite.com",
    "squarespace.com",
    "s3.amazonaws.com",
    "sharepoint.com",
    "duckdns.org",
    "dyndns.org",
    "no-ip.org",
    "translate.goog",
    "blogspot.co.uk",
    "neocities.org",
    "surge.sh",
    "bitbucket.io",
    "readthedocs.io",
    "carrd.co",
    "webflow.io",
    "framer.website",
];

fn shared(suffix: &str) -> bool {
    SHARED_SUFFIXES
        .iter()
        .any(|s| s.eq_ignore_ascii_case(suffix))
}

fn normalize_host(host: &str) -> String {
    host.trim_end_matches('.').to_lowercase()
}

fn is_ip(host: &str) -> bool {
    let h = host.trim_matches(['[', ']']);
    h.parse::<IpAddr>().is_ok()
        || (!h.is_empty() && h.bytes().all(|b| b.is_ascii_digit() || b == b'.'))
}

/// example.com for www.example.com, ignoring www only when it leaves a dotted name.
pub fn bare_host(host: &str) -> String {
    let h = normalize_host(host);
    if h.starts_with("www.") && h.matches('.').count() >= 2 {
        h[4..].to_string()
    } else {
        h
    }
}

/// example.com for login.example.com, example.co.uk for www.example.co.uk. IPs and single labels stay exact.
pub fn login_domain(host: &str) -> String {
    if host.is_empty() {
        return String::new();
    }
    let h = normalize_host(host);
    if is_ip(&h) || !h.contains('.') {
        return h;
    }
    let labels: Vec<&str> = h.split('.').collect();
    let n = labels.len();
    for take in (1..=4.min(n - 1)).rev() {
        let suffix = labels[n - take..].join(".");
        if take >= 2 && shared(&suffix) {
            return labels[n - take - 1..].join(".");
        }
    }
    labels[n - 2..].join(".")
}

/// 0 = same host, 1 = same host apart from www, 2 = another host on the same registrable domain, -1 = no match.
/// Scheme and port checks stay with the caller's URI parser; this compares host names only.
pub fn login_host_rank(saved: &str, page: &str) -> i32 {
    let (a, b) = (normalize_host(saved), normalize_host(page));
    if a.is_empty() || b.is_empty() {
        return -1;
    }
    if a == b {
        return 0;
    }
    if bare_host(&a) == bare_host(&b) {
        return 1;
    }
    if is_ip(&a) || is_ip(&b) {
        return -1;
    }
    let (da, db) = (login_domain(&a), login_domain(&b));
    if da.contains('.') && da == db && !shared(&da) {
        2
    } else {
        -1
    }
}

// ----- Text from pages, feeds and settings -----

/// At most max UTF-16 units (the length the shell and .NET see) and no control characters.
pub fn text_ok(value: &str, max: usize) -> bool {
    value.encode_utf16().count() <= max && !value.chars().any(char::is_control)
}

// ----- Release Calendar -----

fn leap(y: i64) -> bool {
    (y % 4 == 0 && y % 100 != 0) || y % 400 == 0
}

/// Days since 0001-01-01 for an exact yyyy-MM-dd date (the same count as DateTime.Ticks / TicksPerDay),
/// or -1 for TBA and anything else.
pub fn release_day(date: &str) -> i64 {
    let b = date.as_bytes();
    if b.len() != 10 || b[4] != b'-' || b[7] != b'-' {
        return -1;
    }
    let digits = |r: std::ops::Range<usize>| -> Option<i64> {
        b[r].iter().try_fold(0i64, |acc, &c| {
            c.is_ascii_digit().then(|| acc * 10 + i64::from(c - b'0'))
        })
    };
    let (Some(y), Some(m), Some(d)) = (digits(0..4), digits(5..7), digits(8..10)) else {
        return -1;
    };
    let month_days = [
        31,
        if leap(y) { 29 } else { 28 },
        31,
        30,
        31,
        30,
        31,
        31,
        30,
        31,
        30,
        31,
    ];
    if y < 1 || !(1..=12).contains(&m) || d < 1 || d > month_days[(m - 1) as usize] {
        return -1;
    }
    let py = y - 1;
    let mut days = py * 365 + py / 4 - py / 100 + py / 400;
    days += month_days[..(m - 1) as usize].iter().sum::<i64>();
    days + d - 1
}

/// Kept when undated (TBA) or no more than a week in the past.
pub fn release_visible(date: &str, today: i64) -> bool {
    let d = release_day(date);
    d < 0 || d >= today - 7
}

// ----- Weather (Open-Meteo) -----

/// Uri.EscapeDataString: everything but unreserved characters is percent-encoded as UTF-8.
pub fn escape_data(s: &str) -> String {
    let mut out = String::with_capacity(s.len());
    for b in s.bytes() {
        if b.is_ascii_alphanumeric() || b"-._~".contains(&b) {
            out.push(b as char);
        } else {
            out.push_str(&format!("%{b:02X}"));
        }
    }
    out
}

pub fn geocode_url(place: &str) -> String {
    let zip = place.len() == 5 && place.bytes().all(|b| b.is_ascii_digit());
    format!(
        "https://geocoding-api.open-meteo.com/v1/search?count=1&language=en&format=json&name={}{}",
        escape_data(place),
        if zip { "&countryCode=US" } else { "" }
    )
}

/// "0.####": up to four decimals, no trailing zeros.
fn coordinate(v: f64) -> String {
    let v = if v.is_finite() { v } else { 0.0 };
    let s = format!("{v:.4}");
    let s = s.trim_end_matches('0').trim_end_matches('.');
    if s == "-0" {
        "0".to_string()
    } else {
        s.to_string()
    }
}

pub fn forecast_url(lat: f64, lon: f64, celsius: bool) -> String {
    format!(
        "https://api.open-meteo.com/v1/forecast?latitude={}&longitude={}&current=temperature_2m,apparent_temperature,weather_code,is_day&daily=weather_code,temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=5&temperature_unit={}",
        coordinate(lat),
        coordinate(lon),
        if celsius { "celsius" } else { "fahrenheit" }
    )
}

// ----- Password import -----

pub const HEADER_URL: i32 = 1;
pub const HEADER_USER: i32 = 2;
pub const HEADER_PASSWORD: i32 = 3;

/// Chrome, Edge, Firefox, Safari/iPhone, Bitwarden, LastPass, 1Password and Dashlane export headers.
pub fn csv_header(name: &str) -> i32 {
    match name.trim().to_lowercase().as_str() {
        "url" | "website" | "site" | "origin" | "login_uri" | "login uri" | "web site"
        | "hostname" | "login url" | "address" | "uri" => HEADER_URL,
        "username" | "user" | "email" | "login_username" | "login" | "user name"
        | "email address" | "login name" => HEADER_USER,
        "password" | "login_password" => HEADER_PASSWORD,
        _ => 0,
    }
}

// ----- FFI -----

/// # Safety
/// Input must be null or null-terminated UTF-8. Free the result with px_string_free.
#[no_mangle]
pub unsafe extern "C" fn px_popup_path(raw: *const c_char) -> *mut c_char {
    out_string(popup_path(text(raw)))
}
/// # Safety
/// Input must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_extension_id(id: *const c_char) -> i32 {
    flag(extension_id(text(id)))
}
/// # Safety
/// Input must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_archive_host(host: *const c_char) -> i32 {
    flag(archive_host(text(host)))
}
/// # Safety
/// Input must be null or null-terminated UTF-8. Free the result with px_string_free.
#[no_mangle]
pub unsafe extern "C" fn px_login_domain(host: *const c_char) -> *mut c_char {
    out_string(Some(login_domain(text(host))))
}
/// # Safety
/// Inputs must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_login_host_rank(saved: *const c_char, page: *const c_char) -> i32 {
    login_host_rank(text(saved), text(page))
}
/// # Safety
/// Input must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_text_ok(value: *const c_char, max: i32) -> i32 {
    flag(max >= 0 && text_ok(text(value), max as usize))
}
/// # Safety
/// Input must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_release_day(date: *const c_char) -> i64 {
    release_day(text(date))
}
/// # Safety
/// Input must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_release_visible(date: *const c_char, today: i64) -> i32 {
    flag(release_visible(text(date), today))
}
/// # Safety
/// Input must be null or null-terminated UTF-8. Free the result with px_string_free.
#[no_mangle]
pub unsafe extern "C" fn px_geocode_url(place: *const c_char) -> *mut c_char {
    out_string(Some(geocode_url(text(place))))
}
#[no_mangle]
pub extern "C" fn px_forecast_url(lat: f64, lon: f64, celsius: i32) -> *mut c_char {
    out_string(Some(forecast_url(lat, lon, celsius != 0)))
}
/// # Safety
/// Input must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_csv_header(name: *const c_char) -> i32 {
    csv_header(text(name))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn popup_paths() {
        assert_eq!(popup_path("popup.html").as_deref(), Some("popup.html"));
        assert_eq!(
            popup_path("  ui/p.html?tab=1 ").as_deref(),
            Some("ui/p.html?tab=1")
        );
        assert_eq!(
            popup_path("a-b_c/d.e.html?x=1&y=z.w").as_deref(),
            Some("a-b_c/d.e.html?x=1&y=z.w")
        );
        for bad in [
            "../x.html",
            "/x.html",
            "https://evil.test/",
            "a\\b.html",
            "javascript:alert(1)",
            "p.html#x",
            "",
            "  ",
            "a b.html",
            "p.html?x=1?y",
            "p.html?x=<",
            "?x=1",
            "ü.html",
            "a/../b.html",
        ] {
            assert_eq!(popup_path(bad), None, "{bad:?}");
        }
        assert_eq!(popup_path(&"a".repeat(201)), None);
        assert!(popup_path(&"a".repeat(200)).is_some());
    }
    #[test]
    fn extension_ids() {
        assert!(extension_id("abcdefghijklmnopabcdefghijklmnop"));
        assert!(!extension_id("abcdefghijklmnopabcdefghijklmnoq"));
        assert!(!extension_id("ABCDEFGHIJKLMNOPABCDEFGHIJKLMNOP"));
        assert!(!extension_id("abc"));
        assert!(!extension_id(""));
    }
    #[test]
    fn archive_hosts() {
        for h in [
            "archive.is",
            "archive.ph",
            "archive.today",
            "archive.li",
            "archive.md",
            "archive.vn",
            "archive.fo",
            "ARCHIVE.PH.",
        ] {
            assert!(archive_host(h), "{h}");
        }
        for h in [
            "archive.org",
            "web.archive.org",
            "archive.is.evil.test",
            "evilarchive.is",
            "",
        ] {
            assert!(!archive_host(h), "{h}");
        }
    }
    #[test]
    fn registrable_domains() {
        assert_eq!(login_domain("www.example.co.uk"), "example.co.uk");
        assert_eq!(login_domain("login.example.com"), "example.com");
        assert_eq!(login_domain("alice.github.io"), "alice.github.io");
        assert_eq!(login_domain("a.b.alice.github.io"), "alice.github.io");
        assert_eq!(login_domain("localhost"), "localhost");
        assert_eq!(login_domain("Example.COM."), "example.com");
        assert_eq!(login_domain("192.0.2.1.1"), "192.0.2.1.1");
        assert_eq!(login_domain("[::1]"), "[::1]");
        assert_eq!(login_domain("x.blogspot.co.uk"), "x.blogspot.co.uk");
        assert_eq!(login_domain(""), "");
        assert_eq!(SHARED_SUFFIXES.len(), 110);
    }
    #[test]
    fn login_host_ranks() {
        assert_eq!(login_host_rank("example.com", "EXAMPLE.com."), 0);
        assert_eq!(login_host_rank("www.example.com", "example.com"), 1);
        assert_eq!(login_host_rank("example.com", "www.example.com"), 1);
        assert_eq!(login_host_rank("login.example.com", "example.com"), 2);
        assert_eq!(login_host_rank("a.example.co.uk", "b.example.co.uk"), 2);
        assert_eq!(login_host_rank("alice.github.io", "bob.github.io"), -1);
        assert_eq!(login_host_rank("a.co.uk", "b.co.uk"), -1);
        assert_eq!(login_host_rank("example.com", "example.org"), -1);
        assert_eq!(login_host_rank("10.0.0.1", "10.0.0.2"), -1);
        assert_eq!(login_host_rank("www.com", "com"), -1);
        assert_eq!(login_host_rank("", "example.com"), -1);
        assert_eq!(bare_host("www.example.com"), "example.com");
        assert_eq!(bare_host("www.com"), "www.com");
    }
    #[test]
    fn text_sanitizer() {
        assert!(text_ok("Springfield, TX", 80));
        assert!(text_ok("", 80));
        assert!(!text_ok("bad\u{1}", 80));
        assert!(!text_ok("line\nbreak", 80));
        assert!(!text_ok("del\u{7f}", 80));
        assert!(!text_ok(&"x".repeat(81), 80));
        assert!(text_ok(&"ü".repeat(80), 80));
        assert!(!text_ok(&"😀".repeat(41), 80));
    }
    #[test]
    fn release_dates() {
        assert_eq!(release_day("0001-01-01"), 0);
        assert_eq!(release_day("1970-01-01"), 719_162);
        assert_eq!(release_day("2026-12-13"), 739_962);
        assert_eq!(release_day("2024-02-29"), 738_944);
        for bad in [
            "2023-02-29",
            "2027-13-01",
            "2027-00-10",
            "2027-04-31",
            "TBA",
            "",
            "2027-1-01",
            "2027/01/01",
            "0000-01-01",
            "２０２７-01-01",
        ] {
            assert_eq!(release_day(bad), -1, "{bad}");
        }
        let today = release_day("2026-12-13");
        assert!(release_visible("2026-12-06", today));
        assert!(!release_visible("2026-12-05", today));
        assert!(release_visible("TBA", today));
        assert!(release_visible("2027-06-01", today));
    }
    #[test]
    fn open_meteo_urls() {
        assert!(geocode_url("62704").ends_with("name=62704&countryCode=US"));
        assert!(geocode_url("Springfield, TX").ends_with("name=Springfield%2C%20TX"));
        assert!(geocode_url("Zürich").ends_with("name=Z%C3%BCrich"));
        assert!(!geocode_url("627046").contains("countryCode"));
        assert!(forecast_url(39.78, -89.65, true).contains("latitude=39.78&longitude=-89.65"));
        assert!(
            forecast_url(1.0, 2.0, true).contains("latitude=1&longitude=2&")
                && forecast_url(1.0, 2.0, true).ends_with("celsius")
        );
        assert!(forecast_url(1.0, 2.0, false).ends_with("fahrenheit"));
        assert!(forecast_url(33.123456, -0.00001, false).contains("latitude=33.1235&longitude=0&"));
        assert_eq!(escape_data("a b&c/~"), "a%20b%26c%2F~");
    }
    #[test]
    fn password_headers() {
        for h in [
            "url",
            " URL ",
            "login_uri",
            "Web Site",
            "hostname",
            "origin",
        ] {
            assert_eq!(csv_header(h), HEADER_URL, "{h}");
        }
        for h in ["username", "Email Address", "login_username", "login"] {
            assert_eq!(csv_header(h), HEADER_USER, "{h}");
        }
        assert_eq!(csv_header("password"), HEADER_PASSWORD);
        assert_eq!(csv_header("login_password"), HEADER_PASSWORD);
        assert_eq!(csv_header("notes"), 0);
        assert_eq!(csv_header("login_totp"), 0);
    }
}
