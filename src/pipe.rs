//! Shared by the native host and its stdio launcher. Only accept the sibling executable.
use std::{env, ffi::c_void, os::windows::ffi::OsStringExt, path::PathBuf};
pub type Handle = *mut c_void;
#[link(name = "kernel32")]
extern "system" {
    fn GetNamedPipeServerProcessId(h: Handle, p: *mut u32) -> i32;
    fn GetNamedPipeClientProcessId(h: Handle, p: *mut u32) -> i32;
    fn ProcessIdToSessionId(pid: u32, session: *mut u32) -> i32;
    fn OpenProcess(access: u32, inherit: i32, pid: u32) -> Handle;
    fn QueryFullProcessImageNameW(h: Handle, flags: u32, path: *mut u16, len: *mut u32) -> i32;
    fn CloseHandle(h: Handle) -> i32;
}
fn session(pid: u32) -> Option<u32> {
    let mut s = 0;
    (unsafe { ProcessIdToSessionId(pid, &mut s) } != 0).then_some(s)
}
pub fn endpoint(test: u32) -> Option<String> {
    let session = session(std::process::id())?;
    let dir = env::current_exe()
        .ok()?
        .canonicalize()
        .ok()?
        .parent()?
        .to_string_lossy()
        .to_lowercase();
    let id = dir.bytes().fold(0xcbf29ce484222325u64, |n, b| {
        (n ^ b as u64).wrapping_mul(0x100000001b3)
    });
    Some(format!(r"\\.\pipe\Project-X-MCP-{session}-{id:x}-{test}"))
}
pub fn sibling(name: &str) -> Option<PathBuf> {
    Some(env::current_exe().ok()?.with_file_name(name))
}
pub fn verified(h: Handle, server: bool, test: u32) -> bool {
    let mut pid = 0;
    unsafe {
        let ok = if server {
            GetNamedPipeServerProcessId(h, &mut pid)
        } else {
            GetNamedPipeClientProcessId(h, &mut pid)
        };
        if ok == 0
            || pid == 0
            || (server && test != 0 && pid != test)
            || session(pid) != session(std::process::id())
        {
            return false;
        }
        let process = OpenProcess(0x1000, 0, pid);
        if process.is_null() {
            return false;
        }
        let mut buf = vec![0u16; 32768];
        let mut len = buf.len() as u32;
        let ok = QueryFullProcessImageNameW(process, 0, buf.as_mut_ptr(), &mut len);
        CloseHandle(process);
        if ok == 0 {
            return false;
        }
        let actual = PathBuf::from(std::ffi::OsString::from_wide(&buf[..len as usize]));
        let name = if server {
            "Project-X.exe"
        } else {
            "Project-X-MCP.exe"
        };
        sibling(name)
            .and_then(|p| p.canonicalize().ok())
            .zip(actual.canonicalize().ok())
            .is_some_and(|(a, b)| a == b)
    }
}
pub const MAX: u64 = 65536;
#[allow(dead_code)]
pub fn line(reader: &mut impl std::io::BufRead, limit: u64) -> std::io::Result<Option<Vec<u8>>> {
    use std::io::{BufRead, Read};
    let mut data = Vec::new();
    if reader.take(limit + 1).read_until(b'\n', &mut data)? == 0 {
        return Ok(None);
    }
    if data.len() as u64 > limit || data.contains(&0) {
        return Err(std::io::Error::new(
            std::io::ErrorKind::InvalidData,
            "Invalid MCP frame",
        ));
    }
    if data.last() == Some(&b'\n') {
        data.pop();
    }
    if data.last() == Some(&b'\r') {
        data.pop();
    }
    Ok(Some(data))
}
#[test]
fn framing() {
    let mut stream = &b"one\r\ntwo\nlast"[..];
    for item in ["one", "two", "last"] {
        assert_eq!(line(&mut stream, 8).unwrap().unwrap(), item.as_bytes());
    }
    assert!(line(&mut stream, 8).unwrap().is_none());
    assert!(line(&mut &b"xx\0\n"[..], 8).is_err());
    assert!(line(&mut &b"oversize"[..], 4).is_err());
}
