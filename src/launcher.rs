mod pipe;
use std::{
    fs::OpenOptions,
    io::{self, BufReader, Write},
    os::windows::{fs::OpenOptionsExt, io::AsRawHandle},
    process::{Command, Stdio},
    time::{Duration, Instant},
};
fn main() -> io::Result<()> {
    let test = match std::env::args().nth(1) {
        None => 0,
        Some(arg) => arg
            .strip_prefix("--test-pid=")
            .and_then(|s| s.parse::<u32>().ok())
            .filter(|n| *n != 0)
            .ok_or_else(|| io::Error::other("Unexpected launcher argument"))?,
    };
    proxy(test)
}
fn connect(test: u32) -> io::Result<std::fs::File> {
    let path =
        pipe::endpoint(test).ok_or_else(|| io::Error::other("Cannot determine pipe name"))?;
    let start = Instant::now();
    let mut child: Option<std::process::Child> = None;
    let channel = loop {
        // SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION
        match OpenOptions::new()
            .read(true)
            .write(true)
            .security_qos_flags(0x110000)
            .open(&path)
        {
            Ok(file) => break file,
            Err(e) => {
                if start.elapsed() > Duration::from_secs(20)
                    || !matches!(e.raw_os_error(), Some(2 | 231))
                {
                    return Err(e);
                }
                if let Some(proc) = child.as_mut() {
                    if let Some(code) = proc.try_wait()? {
                        if code.code() == Some(24) || start.elapsed() > Duration::from_secs(4) {
                            return Err(io::Error::other("MCP unavailable. Open the same copy of Project-X in Standard mode."));
                        }
                    }
                }
                if child.is_none() && test == 0 && e.raw_os_error() == Some(2) {
                    let exe = pipe::sibling("Project-X.exe")
                        .ok_or_else(|| io::Error::other("Browser missing"))?;
                    child = Some(
                        Command::new(&exe)
                            .arg("--wake-mcp")
                            .current_dir(exe.parent().unwrap())
                            .stdin(Stdio::null())
                            .stdout(Stdio::null())
                            .stderr(Stdio::null())
                            .spawn()?,
                    );
                }
                std::thread::sleep(Duration::from_millis(80));
            }
        }
    };
    if !pipe::verified(channel.as_raw_handle(), true, test) {
        return Err(io::Error::other("Unexpected browser process"));
    }
    Ok(channel)
}
fn proxy(test: u32) -> io::Result<()> {
    use std::sync::{Arc, Mutex};
    let handshake = Arc::new(Mutex::new(Vec::<Vec<u8>>::new()));
    let mut input = io::stdin().lock();
    let mut next = pipe::line(&mut input, pipe::MAX)?;
    while next.is_some() {
        let mut channel = connect(test)?;
        let mut reader = BufReader::new(channel.try_clone()?);
        let saved = handshake.lock().unwrap().clone();
        for (i, message) in saved.iter().enumerate() {
            channel.write_all(message)?;
            channel.write_all(b"\n")?;
            let ack = pipe::line(&mut reader, pipe::MAX + 3)?
                .ok_or_else(|| io::Error::other("Handshake failed"))?;
            if !ack.starts_with(&[1, (i + 1) as u8]) {
                return Err(io::Error::other("MCP session could not resume"));
            }
            if i == 0 && pipe::line(&mut reader, pipe::MAX * 2)?.is_none() {
                return Err(io::Error::other("Browser closed"));
            }
        }
        let cache = handshake.clone();
        let pump = std::thread::spawn(move || -> io::Result<()> {
            let mut out = io::stdout().lock();
            loop {
                if reader.buffer().is_empty() {
                    extern "system" {
                        fn PeekNamedPipe(
                            h: pipe::Handle,
                            b: pipe::Handle,
                            n: u32,
                            read: pipe::Handle,
                            available: *mut u32,
                            left: pipe::Handle,
                        ) -> i32;
                    }
                    let null = std::ptr::null_mut();
                    let mut available = 0;
                    if unsafe {
                        PeekNamedPipe(
                            reader.get_ref().as_raw_handle(),
                            null,
                            0,
                            null,
                            &mut available,
                            null,
                        )
                    } == 0
                    {
                        break;
                    }
                    if available == 0 {
                        std::thread::sleep(Duration::from_millis(10));
                        continue;
                    }
                }
                let Some(line) = pipe::line(&mut reader, 16 * 1024 * 1024)? else {
                    break;
                };
                if line.first() == Some(&1) && line.len() > 2 {
                    let mut entries = cache.lock().unwrap();
                    if entries.len() + 1 == line[1] as usize && entries.len() < 2 {
                        entries.push(line[2..].to_vec())
                    }
                } else if !line.is_empty() {
                    out.write_all(&line)?;
                    out.write_all(b"\n")?;
                    out.flush()?;
                }
            }
            Ok(())
        });
        while let Some(mut frame) = next.take() {
            if pump.is_finished() {
                next = Some(frame);
                break;
            }
            if !frame.is_empty() {
                frame.push(b'\n');
                // Never retry a write that could have executed before a disconnect.
                channel.write_all(&frame)?;
            }
            next = pipe::line(&mut input, pipe::MAX)?;
        }
        if next.is_none() {
            let _ = channel.write_all(b"\n");
        }
        drop(channel);
        let result = pump
            .join()
            .map_err(|_| io::Error::other("MCP reader stopped"))?;
        if let Err(err) = result {
            if !matches!(
                err.kind(),
                io::ErrorKind::BrokenPipe | io::ErrorKind::UnexpectedEof
            ) {
                return Err(err);
            }
        }
    }
    Ok(())
}
