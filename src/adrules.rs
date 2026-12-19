//! Ad-layer host and path rules for YouTube, streaming/audio sites and social feeds. Every rule names an
//! ad-only host or an ad-only path, so media CDNs, manifests (including server-side ad insertion streams),
//! sign-in and Widevine license endpoints are never matched.
use crate::{flag, text};
use std::ffi::c_char;

/// Streaming and audio sites whose ad breaks media-ads.js handles. Only these (and YouTube) get the skip channel.
pub const MEDIA_AD_SITES: &[&str] = &[
    "spotify.com", "soundcloud.com", "pandora.com", "iheart.com", "tunein.com", "deezer.com", "music.amazon.com", "tidal.com", "bandcamp.com",
    "netflix.com", "primevideo.com", "disneyplus.com", "hulu.com", "max.com", "hbomax.com", "paramountplus.com", "peacocktv.com", "crunchyroll.com", "plex.tv",
    "vimeo.com", "rumble.com", "twitch.tv", "kick.com", "music.apple.com", "tv.apple.com", "podcasts.apple.com",
];
/// Social feeds whose sponsored cards media-ads.js hides. They never get the host channel.
pub const SOCIAL_AD_SITES: &[&str] = &[
    "facebook.com", "messenger.com", "instagram.com", "threads.com", "threads.net", "x.com", "twitter.com", "tiktok.com",
    "snapchat.com", "reddit.com", "linkedin.com", "pinterest.com", "bsky.app", "mastodon.social", "tumblr.com", "web.whatsapp.com", "web.telegram.org",
    "discord.com", "app.slack.com", "teams.microsoft.com",
];
/// Ad, VAST and ad-telemetry hosts of media and social platforms (and their subdomains).
pub const MEDIA_AD_HOSTS: &[&str] = &[
    "promoted.soundcloud.com", "ads.soundcloud.com",
    "adeventtracker.spotify.com", "ads-fa.spotify.com",
    "pubads.g.doubleclick.net", "securepubads.g.doubleclick.net", "googleads.g.doubleclick.net", "ad.doubleclick.net", "pagead2.googlesyndication.com", "tpc.googlesyndication.com", "s0.2mdn.net",
    "fwmrm.net", "search.spotxchange.com", "innovid.com", "moatads.com", "adsafeprotected.com", "doubleverify.com", "amazon-adsystem.com",
    "ads.hulu.com", "ads-e-darwin.hulustream.com", "ads-v-darwin.hulustream.com", "ads-a-darwin.hulustream.com",
    "adserver.pandora.com", "ads.pandora.com", "ads.rmbl.ws", "synchrobox.adswizz.com",
    "alb.reddit.com", "px.ads.linkedin.com", "an.facebook.com", "ct.pinterest.com", "analytics.tiktok.com",
];
/// Ad-only paths on shared API hosts. A rule ending in '/' matches its subtree; otherwise the next character
/// must end the segment.
pub const MEDIA_AD_PATHS: &[(&str, &str)] = &[
    ("api-v2.soundcloud.com", "/audio-ads"), ("api-v2.soundcloud.com", "/promoted"),
    ("spclient.wg.spotify.com", "/ads/"), ("spclient.wg.spotify.com", "/ad-logic/"), ("spclient.wg.spotify.com", "/gabo-receiver-service/"),
];
const YOUTUBE_AD_PATHS: &[&str] = &["/pagead/", "/api/stats/ads", "/ptracking/ads", "/youtubei/v1/player/ad_"];

fn ends_with_ci(host: &str, suffix: &str) -> bool {
    let (h, s) = (host.as_bytes(), suffix.as_bytes());
    h.len() >= s.len() && h[h.len() - s.len()..].eq_ignore_ascii_case(s)
}

/// The site itself or one of its subdomains, ignoring ASCII case. Look-alike suffixes never match.
pub fn on_site(host: &str, site: &str) -> bool {
    let (h, s) = (host.as_bytes(), site.as_bytes());
    host.eq_ignore_ascii_case(site) || (h.len() > s.len() && h[h.len() - s.len() - 1] == b'.' && ends_with_ci(host, site))
}

pub fn youtube(host: &str) -> bool {
    host == "youtube.com" || ends_with_ci(host, ".youtube.com")
}

pub fn youtube_ad(host: &str, path: &str) -> bool {
    youtube(host) && YOUTUBE_AD_PATHS.iter().any(|p| path.starts_with(p))
}

pub fn media_ad_host(host: &str) -> bool {
    !host.is_empty() && MEDIA_AD_SITES.iter().any(|s| on_site(host, s))
}

pub fn social_ad_host(host: &str) -> bool {
    !host.is_empty() && SOCIAL_AD_SITES.iter().any(|s| on_site(host, s))
}

pub fn ad_skip_host(host: &str) -> bool {
    !host.is_empty() && (youtube(host) || media_ad_host(host))
}

pub fn media_ad(scheme: &str, host: &str, path: &str) -> bool {
    if scheme != "https" && scheme != "http" {
        return false;
    }
    if MEDIA_AD_HOSTS.iter().any(|h| on_site(host, h)) {
        return true;
    }
    MEDIA_AD_PATHS.iter().any(|(h, p)| {
        host.eq_ignore_ascii_case(h)
            && path.starts_with(p)
            && (p.ends_with('/') || path.len() == p.len() || matches!(path.as_bytes()[p.len()], b'/' | b'?'))
    })
}

/// # Safety
/// Host must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_youtube_host(host: *const c_char) -> i32 {
    flag(youtube(text(host)))
}
/// # Safety
/// Inputs must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_youtube_ad(host: *const c_char, path: *const c_char) -> i32 {
    flag(youtube_ad(text(host), text(path)))
}
/// # Safety
/// Host must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_media_ad_host(host: *const c_char) -> i32 {
    flag(media_ad_host(text(host)))
}
/// # Safety
/// Host must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_social_ad_host(host: *const c_char) -> i32 {
    flag(social_ad_host(text(host)))
}
/// # Safety
/// Host must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_ad_skip_host(host: *const c_char) -> i32 {
    flag(ad_skip_host(text(host)))
}
/// # Safety
/// Inputs must be null or null-terminated UTF-8.
#[no_mangle]
pub unsafe extern "C" fn px_media_ad(scheme: *const c_char, host: *const c_char, path: *const c_char) -> i32 {
    flag(media_ad(text(scheme), text(host), text(path)))
}

#[cfg(test)]
mod tests {
    use super::*;

    fn split(url: &str) -> (&str, &str, &str) {
        let (scheme, rest) = url.split_once("://").unwrap();
        let (host, path) = rest.split_at(rest.find('/').unwrap_or(rest.len()));
        let path = path.split(['?', '#']).next().unwrap();
        (scheme, host, if path.is_empty() { "/" } else { path })
    }
    fn ad(url: &str) -> bool {
        let (s, h, p) = split(url);
        media_ad(s, h, p)
    }

    #[test]
    fn site_boundaries() {
        assert!(on_site("www.hulu.com", "hulu.com") && on_site("HULU.com", "hulu.com"));
        assert!(!on_site("hulu.com.evil.test", "hulu.com") && !on_site("evilhulu.com", "hulu.com") && !on_site("", "hulu.com"));
    }
    #[test]
    fn youtube_rules() {
        assert!(youtube("youtube.com") && youtube("www.youtube.com") && youtube("m.YouTube.com"));
        assert!(!youtube("notyoutube.com") && !youtube("youtube.com.evil.test") && !youtube(""));
        assert!(youtube_ad("www.youtube.com", "/pagead/interaction"));
        assert!(youtube_ad("www.youtube.com", "/youtubei/v1/player/ad_break"));
        assert!(youtube_ad("www.youtube.com", "/api/stats/ads"));
        assert!(!youtube_ad("www.youtube.com", "/watch"));
        assert!(!youtube_ad("example.org", "/pagead/x"));
    }
    #[test]
    fn media_ads_blocked() {
        for u in [
            "https://api-v2.soundcloud.com/audio-ads?client_id=x", "https://api-v2.soundcloud.com/promoted/tracks", "https://promoted.soundcloud.com/x",
            "https://ads.soundcloud.com/v1", "https://spclient.wg.spotify.com/ads/v2/config", "https://spclient.wg.spotify.com/ad-logic/state",
            "https://spclient.wg.spotify.com/gabo-receiver-service/v3/events", "https://pubads.g.doubleclick.net/gampad/ads?iu=/hulu",
            "https://ads-e-darwin.hulustream.com/a.mp4", "https://5be16.v.fwmrm.net/ad/g/1", "https://aax.amazon-adsystem.com/e/dtb/bid",
            "https://ads.rmbl.ws/x", "https://alb.reddit.com/i.gif", "http://ads.hulu.com/x",
        ] {
            assert!(ad(u), "{u}");
        }
    }
    #[test]
    fn media_content_kept() {
        for u in [
            "https://api-v2.soundcloud.com/tracks/1", "https://api-v2.soundcloud.com/audio-adsx", "https://cf-media.sndcdn.com/a.mp3", "https://soundcloud.com/",
            "https://spclient.wg.spotify.com/storage-resolve/files/audio", "https://spclient.wg.spotify.com/widevine-license/v1/audio/license",
            "https://spclient.wg.spotify.com/adsx", "https://audio-ak-spotify-com.akamaized.net/audio/a", "https://accounts.spotify.com/login",
            "https://open.spotify.com/", "https://play.hulu.com/v6/playlist", "https://manifest-dp.hulustream.com/a.mpd", "https://www.hulu.com/watch/x",
            "https://disney.playback.edge.bamgrid.com/widevine/v1/obtain-license", "https://dai.google.com/linear/hls/event/a/master.m3u8",
            "https://ipv4-c001.1.oca.nflxvideo.net/range/0-1", "https://www.paramountplus.com/", "https://usher.ttvnw.net/api/channel/hls/a.m3u8",
            "https://www.reddit.com/", "https://promoted.soundcloud.com.evil.test/", "wss://ads.hulu.com/x",
        ] {
            assert!(!ad(u), "{u}");
        }
        assert!(media_ad("https", "api-v2.soundcloud.com", "/promoted"));
    }
    #[test]
    fn skip_and_social_allowlists() {
        for h in ["www.hulu.com", "open.spotify.com", "soundcloud.com", "www.twitch.tv", "www.youtube.com"] {
            assert!(ad_skip_host(h), "{h}");
        }
        for h in ["www.reddit.com", "hulu.com.evil.test", "www.amazon.com", ""] {
            assert!(!ad_skip_host(h), "{h}");
        }
        assert!(social_ad_host("www.reddit.com") && social_ad_host("x.com") && social_ad_host("web.whatsapp.com"));
        assert!(!social_ad_host("example.org") && !social_ad_host("whatsapp.com") && !social_ad_host(""));
        assert!(media_ad_host("music.apple.com") && !media_ad_host("apple.com") && !media_ad_host(""));
        assert_eq!((MEDIA_AD_SITES.len(), SOCIAL_AD_SITES.len(), MEDIA_AD_HOSTS.len(), MEDIA_AD_PATHS.len()), (26, 20, 31, 5));
    }
}
