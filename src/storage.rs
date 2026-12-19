//! Wave 9b: whether a drive path really lives on local storage. A drive letter alone proves nothing: mapped
//! network drives (DRIVE_REMOTE), SUBST drives that point at a share, and junctions, symlinks or redirected
//! folders that resolve to a UNC target all look like C:\... paths. Every probe fails closed.
use std::os::windows::ffi::OsStrExt;

const DRIVE_REMOVABLE: u32 = 2;
const DRIVE_FIXED: u32 = 3;
const DRIVE_CDROM: u32 = 5;
const DRIVE_RAMDISK: u32 = 6;

const FILE_SHARE_ALL: u32 = 0x7;
const OPEN_EXISTING: u32 = 3;
const FILE_FLAG_BACKUP_SEMANTICS: u32 = 0x0200_0000;
const FILE_FLAG_OPEN_REPARSE_POINT: u32 = 0x0020_0000;
const FILE_ATTRIBUTE_REPARSE_POINT: u32 = 0x400;
const IO_REPARSE_TAG_MOUNT_POINT: u32 = 0xA000_0003;
const IO_REPARSE_TAG_SYMLINK: u32 = 0xA000_000C;
const FSCTL_GET_REPARSE_POINT: u32 = 0x0009_00A8;
const INVALID_HANDLE: isize = -1;

#[link(name = "kernel32")]
extern "system" {
    fn GetDriveTypeW(root: *const u16) -> u32;
    fn QueryDosDeviceW(name: *const u16, target: *mut u16, max: u32) -> u32;
    fn CreateFileW(
        name: *const u16,
        access: u32,
        share: u32,
        security: *mut core::ffi::c_void,
        disposition: u32,
        flags: u32,
        template: isize,
    ) -> isize;
    fn GetFinalPathNameByHandleW(file: isize, path: *mut u16, len: u32, flags: u32) -> u32;
    fn GetFileAttributesW(name: *const u16) -> u32;
    fn DeviceIoControl(
        device: isize,
        code: u32,
        in_buf: *mut core::ffi::c_void,
        in_len: u32,
        out_buf: *mut core::ffi::c_void,
        out_len: u32,
        returned: *mut u32,
        overlapped: *mut core::ffi::c_void,
    ) -> i32;
    fn CloseHandle(handle: *mut core::ffi::c_void) -> i32;
}

struct Handle(isize);
impl Drop for Handle {
    fn drop(&mut self) {
        unsafe { CloseHandle(self.0 as *mut core::ffi::c_void) };
    }
}

fn wide(s: &str) -> Vec<u16> {
    std::ffi::OsStr::new(s)
        .encode_wide()
        .chain(std::iter::once(0))
        .collect()
}

fn from_wide(buf: &[u16]) -> String {
    let end = buf.iter().position(|&c| c == 0).unwrap_or(buf.len());
    String::from_utf16_lossy(&buf[..end])
}

/// Drive letter of a rooted drive path (C:\ or C:/), upper-cased.
pub fn drive_letter(path: &str) -> Option<char> {
    let b = path.as_bytes();
    (b.len() >= 3 && b[0].is_ascii_alphabetic() && b[1] == b':' && (b[2] == b'\\' || b[2] == b'/'))
        .then(|| (b[0] as char).to_ascii_uppercase())
}

fn drive_type(letter: char) -> u32 {
    let root = wide(&format!("{letter}:\\"));
    unsafe { GetDriveTypeW(root.as_ptr()) }
}

/// The first target string of a DOS device (X:), e.g. \Device\HarddiskVolume3 or \??\C:\folder for SUBST.
fn dos_device(letter: char) -> Option<String> {
    let name = wide(&format!("{letter}:"));
    let mut buf = vec![0u16; 4096];
    let n = unsafe { QueryDosDeviceW(name.as_ptr(), buf.as_mut_ptr(), buf.len() as u32) };
    (n != 0).then(|| from_wide(&buf))
}

fn open(path: &str, flags: u32) -> Option<Handle> {
    let w = wide(path);
    let h = unsafe {
        CreateFileW(
            w.as_ptr(),
            0,
            FILE_SHARE_ALL,
            std::ptr::null_mut(),
            OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS | flags,
            0,
        )
    };
    (h != 0 && h != INVALID_HANDLE).then_some(Handle(h))
}

fn final_path(h: &Handle) -> Option<String> {
    let mut buf = vec![0u16; 1024];
    loop {
        let n = unsafe { GetFinalPathNameByHandleW(h.0, buf.as_mut_ptr(), buf.len() as u32, 0) }
            as usize;
        if n == 0 {
            return None;
        }
        if n < buf.len() {
            return Some(String::from_utf16_lossy(&buf[..n]));
        }
        buf = vec![0u16; n + 1];
    }
}

/// The substitute name of a reparse point (junction or symlink), or None when the path is not one.
fn reparse_target(path: &str) -> Option<Option<String>> {
    let w = wide(path);
    let attrs = unsafe { GetFileAttributesW(w.as_ptr()) };
    if attrs == u32::MAX || attrs & FILE_ATTRIBUTE_REPARSE_POINT == 0 {
        return Some(None);
    }
    let h = {
        let handle = unsafe {
            CreateFileW(
                w.as_ptr(),
                0,
                FILE_SHARE_ALL,
                std::ptr::null_mut(),
                OPEN_EXISTING,
                FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT,
                0,
            )
        };
        if handle == 0 || handle == INVALID_HANDLE {
            return None;
        }
        Handle(handle)
    };
    let mut buf = vec![0u8; 16 * 1024];
    let mut returned = 0u32;
    let ok = unsafe {
        DeviceIoControl(
            h.0,
            FSCTL_GET_REPARSE_POINT,
            std::ptr::null_mut(),
            0,
            buf.as_mut_ptr().cast(),
            buf.len() as u32,
            &mut returned,
            std::ptr::null_mut(),
        )
    };
    if ok == 0 || (returned as usize) < 16 {
        return None;
    }
    let tag = u32::from_le_bytes(buf[0..4].try_into().ok()?);
    let u16_at = |i: usize| u16::from_le_bytes([buf[i], buf[i + 1]]) as usize;
    let (start, len) = match tag {
        // Mount points: SubstituteNameOffset@8, SubstituteNameLength@10, PathBuffer@16.
        IO_REPARSE_TAG_MOUNT_POINT => (16 + u16_at(8), u16_at(10)),
        // Symlinks: SubstituteNameOffset@8, SubstituteNameLength@10, Flags@16, PathBuffer@20.
        IO_REPARSE_TAG_SYMLINK => (20 + u16_at(8), u16_at(10)),
        // Other reparse points (cloud placeholders, dedup, WOF) are not redirects.
        _ => return Some(None),
    };
    if start + len > returned as usize || len % 2 != 0 {
        return None;
    }
    let units: Vec<u16> = buf[start..start + len]
        .chunks(2)
        .map(|c| u16::from_le_bytes([c[0], c[1]]))
        .collect();
    Some(Some(String::from_utf16_lossy(&units)))
}

/// A final or substitute path that names a share: \\?\UNC\..., \??\UNC\..., \\server\..., //server/...
pub fn unc_target(p: &str) -> bool {
    let t = p.replace('/', "\\");
    let lower = t.to_ascii_lowercase();
    if lower.starts_with("\\\\?\\unc\\")
        || lower.starts_with("\\??\\unc\\")
        || lower.starts_with("\\\\.\\unc\\")
    {
        return true;
    }
    if lower.starts_with("\\\\?\\") || lower.starts_with("\\??\\") || lower.starts_with("\\\\.\\") {
        // \\?\C:\... is local; \\?\Volume{...} is a local volume.
        return false;
    }
    lower.starts_with("\\\\")
}

/// Local disk, removable disk, CD or RAM disk. DRIVE_REMOTE, unknown and missing roots are not local.
pub fn drive_type_local(kind: u32) -> bool {
    matches!(
        kind,
        DRIVE_REMOVABLE | DRIVE_FIXED | DRIVE_CDROM | DRIVE_RAMDISK
    )
}

/// Device names that are network redirectors.
pub fn device_remote(device: &str) -> bool {
    let d = device.to_ascii_lowercase();
    [
        "\\device\\lanmanredirector",
        "\\device\\mup",
        "\\device\\dfsclient",
        "\\device\\webdavredirector",
        "\\device\\rdpdr",
        "\\device\\hgfs",
        "\\device\\vboxsrv",
        "\\device\\vmware",
    ]
    .iter()
    .any(|p| d.starts_with(p))
}

/// Where a DOS device leads: a SUBST target (\??\...) to check next, or a verdict for a real device.
pub enum DeviceTarget {
    Subst(String),
    Local,
    Remote,
}

pub fn classify_device(device: &str) -> DeviceTarget {
    if device_remote(device) || unc_target(device) {
        return DeviceTarget::Remote;
    }
    if let Some(rest) = device.strip_prefix("\\??\\") {
        // SUBST: X: -> \??\C:\folder (or a share).
        return DeviceTarget::Subst(rest.to_string());
    }
    if device.to_ascii_lowercase().starts_with("\\device\\") {
        return DeviceTarget::Local;
    }
    DeviceTarget::Remote
}

/// Resolve the drive letter through SUBST chains. Returns the drive letter that finally holds the data
/// is local, following at most a few SUBST hops.
fn drive_local(mut letter: char) -> Option<char> {
    for _ in 0..8 {
        if !drive_type_local(drive_type(letter)) {
            return None;
        }
        match classify_device(&dos_device(letter)?) {
            DeviceTarget::Local => return Some(letter),
            DeviceTarget::Remote => return None,
            DeviceTarget::Subst(target) => {
                if unc_target(&target) {
                    return None;
                }
                letter = drive_letter(&target)?;
            }
        }
    }
    None
}

/// Walk each existing prefix of the path and reject junctions or symlinks whose target is a share or on a
/// remote drive. GetFinalPathNameByHandle does not expand a junction that points at \\server\share, so the
/// reparse data itself is read.
fn redirects_local(path: &str) -> bool {
    let normalized = path.replace('/', "\\");
    let Some(letter) = drive_letter(&normalized) else {
        return false;
    };
    let rest = &normalized[3..];
    let mut prefix = format!("{letter}:\\");
    for segment in rest.split('\\').filter(|s| !s.is_empty()) {
        if !prefix.ends_with('\\') {
            prefix.push('\\');
        }
        prefix.push_str(segment);
        match reparse_target(&prefix) {
            None => return false,
            Some(None) => {}
            Some(Some(target)) => {
                if unc_target(&target) {
                    return false;
                }
                let target = target.strip_prefix("\\??\\").unwrap_or(&target).to_string();
                if let Some(l) = drive_letter(&target) {
                    if drive_local(l).is_none() || !redirects_local(&target) {
                        return false;
                    }
                } else if !target.starts_with("\\\\?\\Volume{") {
                    return false;
                }
            }
        }
    }
    true
}

/// True only when the drive path is on local storage: the drive (after SUBST) is not remote, no folder on
/// the way is a junction or symlink to a share, and the resolved final path is not UNC. Missing paths and
/// failed probes are not local.
pub fn local_storage(path: &str) -> bool {
    let Some(letter) = drive_letter(path) else {
        return false;
    };
    if drive_local(letter).is_none() {
        return false;
    }
    if !redirects_local(path) {
        return false;
    }
    let Some(h) = open(path, 0) else {
        return false;
    };
    match final_path(&h) {
        Some(p) => {
            !unc_target(&p)
                && drive_letter(p.strip_prefix("\\\\?\\").unwrap_or(&p))
                    .is_some_and(|l| drive_local(l).is_some())
        }
        None => false,
    }
}

#[cfg(test)]
pub(crate) fn make_junction(link: &str, target: &str) -> bool {
    #[link(name = "kernel32")]
    extern "system" {
        fn CreateFileW(
            name: *const u16,
            access: u32,
            share: u32,
            security: *mut core::ffi::c_void,
            disposition: u32,
            flags: u32,
            template: isize,
        ) -> isize;
        fn DeviceIoControl(
            device: isize,
            code: u32,
            in_buf: *mut core::ffi::c_void,
            in_len: u32,
            out_buf: *mut core::ffi::c_void,
            out_len: u32,
            returned: *mut u32,
            overlapped: *mut core::ffi::c_void,
        ) -> i32;
    }
    const GENERIC_WRITE: u32 = 0x4000_0000;
    const FSCTL_SET_REPARSE_POINT: u32 = 0x0009_00A4;
    let _ = std::fs::create_dir_all(link);
    let w = wide(link);
    let h = unsafe {
        CreateFileW(
            w.as_ptr(),
            GENERIC_WRITE,
            FILE_SHARE_ALL,
            std::ptr::null_mut(),
            OPEN_EXISTING,
            FILE_FLAG_BACKUP_SEMANTICS | FILE_FLAG_OPEN_REPARSE_POINT,
            0,
        )
    };
    if h == 0 || h == INVALID_HANDLE {
        return false;
    }
    let h = Handle(h);
    let sub: Vec<u16> = format!("\\??\\{target}").encode_utf16().collect();
    let print: Vec<u16> = target.encode_utf16().collect();
    let data_len = 8 + sub.len() * 2 + 2 + print.len() * 2 + 2;
    let mut buf = Vec::with_capacity(8 + data_len);
    buf.extend_from_slice(&IO_REPARSE_TAG_MOUNT_POINT.to_le_bytes());
    buf.extend_from_slice(&(data_len as u16).to_le_bytes());
    buf.extend_from_slice(&0u16.to_le_bytes());
    buf.extend_from_slice(&0u16.to_le_bytes());
    buf.extend_from_slice(&((sub.len() * 2) as u16).to_le_bytes());
    buf.extend_from_slice(&(((sub.len() + 1) * 2) as u16).to_le_bytes());
    buf.extend_from_slice(&((print.len() * 2) as u16).to_le_bytes());
    for u in sub
        .iter()
        .chain(std::iter::once(&0))
        .chain(print.iter())
        .chain(std::iter::once(&0))
    {
        buf.extend_from_slice(&u.to_le_bytes());
    }
    let mut returned = 0u32;
    unsafe {
        DeviceIoControl(
            h.0,
            FSCTL_SET_REPARSE_POINT,
            buf.as_mut_ptr().cast(),
            buf.len() as u32,
            std::ptr::null_mut(),
            0,
            &mut returned,
            std::ptr::null_mut(),
        ) != 0
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::process::Command;

    #[test]
    fn classifiers() {
        assert!(unc_target(r"\\?\UNC\server\share\a.html"));
        assert!(unc_target(r"\??\UNC\server\share"));
        assert!(unc_target(r"\\server\share\folder"));
        assert!(unc_target("//server/share"));
        assert!(!unc_target(r"\\?\C:\Users\a.html"));
        assert!(!unc_target(r"\\?\Volume{1234}\a"));
        assert!(!unc_target(r"C:\a"));
        assert!(
            drive_type_local(3)
                && drive_type_local(2)
                && drive_type_local(5)
                && drive_type_local(6)
        );
        assert!(!drive_type_local(4) && !drive_type_local(0) && !drive_type_local(1));
        assert!(matches!(
            classify_device(r"\Device\HarddiskVolume3"),
            DeviceTarget::Local
        ));
        assert!(matches!(
            classify_device(r"\Device\LanmanRedirector\;Z:0000\server\share"),
            DeviceTarget::Remote
        ));
        assert!(matches!(
            classify_device(r"\Device\Mup\;LanmanRedirector\;Y:00\nas\docs"),
            DeviceTarget::Remote
        ));
        assert!(matches!(
            classify_device(r"\Device\WebDavRedirector\x"),
            DeviceTarget::Remote
        ));
        match classify_device(r"\??\C:\folder") {
            DeviceTarget::Subst(t) => assert_eq!(t, r"C:\folder"),
            _ => panic!("subst"),
        }
        assert!(matches!(
            classify_device(r"\??\UNC\server\share"),
            DeviceTarget::Remote
        ));
        assert!(matches!(classify_device(""), DeviceTarget::Remote));
        // Mocked mapped drive: a drive type of DRIVE_REMOTE is never local.
        assert!(!drive_type_local(4));
    }

    fn free_letter() -> Option<char> {
        ('D'..='Z')
            .rev()
            .find(|&l| drive_type(l) == 1 && dos_device(l).is_none())
    }

    #[test]
    fn normal_mapped_and_redirected() {
        let base = std::env::temp_dir().join(format!("px-wave9b-storage-{}", std::process::id()));
        let _ = std::fs::remove_dir_all(&base);
        let local = base.join("local");
        std::fs::create_dir_all(local.join("sub")).unwrap();
        let doc = local.join("sub").join("page.html");
        std::fs::write(&doc, "<p>x</p>").unwrap();
        // Normal drive.
        assert!(local_storage(&local.to_string_lossy()), "normal folder");
        assert!(local_storage(&doc.to_string_lossy()), "normal file");
        assert!(
            !local_storage(&base.join("missing.html").to_string_lossy()),
            "missing path fails closed"
        );
        assert!(!local_storage(r"\\server\share\a.html"));

        // Redirected folder: a junction to a local folder stays local.
        let junction = base.join("junction");
        let status = Command::new("cmd")
            .args(["/c", "mklink", "/J"])
            .arg(&junction)
            .arg(&local)
            .stdout(std::process::Stdio::null())
            .status()
            .unwrap();
        assert!(status.success(), "mklink /J");
        assert!(
            local_storage(&junction.join("sub").join("page.html").to_string_lossy()),
            "local junction"
        );

        // Redirected folder to a share: a junction whose target is UNC is refused even though it is spelled C:\...
        // (mklink /J refuses share targets, so the junction is written directly.)
        let remote_junction = base.join("remote-junction");
        assert!(
            make_junction(
                &remote_junction.to_string_lossy(),
                r"\\localhost\px-wave9b-no-such-share"
            ),
            "junction to a share"
        );
        assert!(
            !local_storage(&remote_junction.to_string_lossy()),
            "junction to a share"
        );
        assert!(
            !local_storage(&remote_junction.join("page.html").to_string_lossy()),
            "file under a junction to a share"
        );
        // A local folder that contains the redirected folder is still local; the redirected child is not.
        assert!(local_storage(&base.to_string_lossy()));

        // Mapped drive stand-in: a SUBST drive onto the local folder is local...
        if let Some(letter) = free_letter() {
            let drive = format!("{letter}:");
            assert!(Command::new("subst")
                .arg(&drive)
                .arg(&local)
                .status()
                .unwrap()
                .success());
            let via = format!("{letter}:\\sub\\page.html");
            let ok_local = local_storage(&via);
            let _ = Command::new("subst").args([&drive, "/D"]).status();
            assert!(ok_local, "subst to a local folder");
        }
        let _ = std::fs::remove_dir(&remote_junction);
        let _ = std::fs::remove_dir(&junction);
        let _ = std::fs::remove_dir_all(&base);
    }
}
