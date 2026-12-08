//! A throwaway library that a SimHub plugin loads, to see how Rust behaves inside SimHub's process.
//! Every export is `extern "C"`. All but the two failure tests catch a panic and return an error value.

use std::fs::OpenOptions;
use std::io::Write;
use std::panic::{AssertUnwindSafe, catch_unwind};
use std::path::PathBuf;
use std::sync::Mutex;
use std::sync::atomic::{AtomicU64, Ordering};
use std::time::{Duration, SystemTime, UNIX_EPOCH};

use axum::Router;
use axum::routing::get;
use tokio::runtime::Runtime;
use tokio::sync::oneshot;

/// The telemetry sample the real boundary would carry, with a 4-byte field first on purpose:
/// that puts the first f64 where 32-bit Rust and 32-bit .NET could disagree.
#[repr(C)]
#[derive(Clone, Copy)]
pub struct ProbeSample {
    pub game_mode: i32,
    pub stage_current_time: f64,
    pub shakedown: u8,
    pub packet_uid: i64,
    pub route_id: i32,
    pub stage_progress: f64,
}

/// UTF-8 text that Rust owns. The caller copies it and hands it back to `probe_buffer_free`.
#[repr(C)]
pub struct ProbeBuffer {
    pub ptr: *mut u8,
    pub len: i32,
}

pub type ProbeCallback = extern "C" fn(text: *const u8, len: i32);

struct Server {
    runtime: Runtime,
    stop: oneshot::Sender<()>,
}

static LOG_PATH: Mutex<Option<PathBuf>> = Mutex::new(None);
static SERVER: Mutex<Option<Server>> = Mutex::new(None);
static CALLBACK: Mutex<Option<ProbeCallback>> = Mutex::new(None);
static TICKS: AtomicU64 = AtomicU64::new(0);
static REQUESTS: AtomicU64 = AtomicU64::new(0);
static PUSHES: AtomicU64 = AtomicU64::new(0);
static CALLBACKS: AtomicU64 = AtomicU64::new(0);

fn log(line: &str) {
    let path = LOG_PATH.lock().ok().and_then(|p| p.clone());
    let Some(path) = path else { return };
    let secs = SystemTime::now().duration_since(UNIX_EPOCH).map(|d| d.as_secs()).unwrap_or(0);
    if let Ok(mut file) = OpenOptions::new().create(true).append(true).open(path) {
        let _ = writeln!(file, "{:02}:{:02}:{:02}Z rust   {line}", secs / 3600 % 24, secs / 60 % 60, secs % 60);
    }
}

fn guard<T>(fallback: T, f: impl FnOnce() -> T) -> T {
    catch_unwind(AssertUnwindSafe(f)).unwrap_or(fallback)
}

fn buffer(text: String) -> *mut ProbeBuffer {
    let mut bytes = text.into_bytes().into_boxed_slice();
    let buffer = ProbeBuffer { ptr: bytes.as_mut_ptr(), len: bytes.len() as i32 };
    std::mem::forget(bytes);
    Box::into_raw(Box::new(buffer))
}

unsafe fn text(ptr: *const u8, len: i32) -> String {
    if ptr.is_null() || len <= 0 {
        return String::new();
    }
    String::from_utf8_lossy(unsafe { std::slice::from_raw_parts(ptr, len as usize) }).into_owned()
}

/// Sets the log file and a panic hook that writes every panic to it. Returns the boundary version.
#[unsafe(no_mangle)]
pub extern "C" fn probe_init(log_path: *const u8, len: i32) -> i32 {
    guard(-1, || {
        *LOG_PATH.lock().unwrap() = Some(PathBuf::from(unsafe { text(log_path, len) }));
        std::panic::set_hook(Box::new(|info| {
            let thread = std::thread::current();
            log(&format!("panic on thread '{}': {info}", thread.name().unwrap_or("unnamed")));
        }));
        log("probe_init");
        1
    })
}

#[unsafe(no_mangle)]
pub extern "C" fn probe_pointer_bits() -> i32 {
    (std::mem::size_of::<usize>() * 8) as i32
}

#[unsafe(no_mangle)]
pub extern "C" fn probe_add(a: i32, b: i32) -> i32 {
    a.wrapping_add(b)
}

/// Hands the text back with its length in characters, so both directions of a string are checked.
#[unsafe(no_mangle)]
pub extern "C" fn probe_echo(ptr: *const u8, len: i32) -> *mut ProbeBuffer {
    guard(std::ptr::null_mut(), || {
        let s = unsafe { text(ptr, len) };
        buffer(format!("{} chars: {s}", s.chars().count()))
    })
}

#[unsafe(no_mangle)]
pub extern "C" fn probe_buffer_free(buffer: *mut ProbeBuffer) {
    guard((), || {
        if buffer.is_null() {
            return;
        }
        unsafe {
            let b = Box::from_raw(buffer);
            drop(Box::from_raw(std::ptr::slice_from_raw_parts_mut(b.ptr, b.len as usize)));
        }
    })
}

#[unsafe(no_mangle)]
pub extern "C" fn probe_sample_size() -> i32 {
    std::mem::size_of::<ProbeSample>() as i32
}

/// Where Rust puts each field, as "game_mode,stage_current_time,shakedown,packet_uid,route_id,stage_progress".
#[unsafe(no_mangle)]
pub extern "C" fn probe_sample_offsets() -> *mut ProbeBuffer {
    guard(std::ptr::null_mut(), || {
        buffer(format!(
            "{},{},{},{},{},{}",
            std::mem::offset_of!(ProbeSample, game_mode),
            std::mem::offset_of!(ProbeSample, stage_current_time),
            std::mem::offset_of!(ProbeSample, shakedown),
            std::mem::offset_of!(ProbeSample, packet_uid),
            std::mem::offset_of!(ProbeSample, route_id),
            std::mem::offset_of!(ProbeSample, stage_progress),
        ))
    })
}

/// Reads every field and returns what Rust saw, so the caller can compare it with what it wrote.
#[unsafe(no_mangle)]
pub extern "C" fn probe_sample_read(sample: *const ProbeSample) -> *mut ProbeBuffer {
    guard(std::ptr::null_mut(), || {
        let s = unsafe { *sample };
        buffer(format!(
            "{},{},{},{},{},{}",
            s.game_mode, s.stage_current_time, s.shakedown, s.packet_uid, s.route_id, s.stage_progress
        ))
    })
}

/// The per-frame call. Returns how many samples have arrived.
#[unsafe(no_mangle)]
pub extern "C" fn probe_push(sample: *const ProbeSample) -> u64 {
    guard(0, || {
        let s = unsafe { *sample };
        std::hint::black_box(s.stage_progress);
        PUSHES.fetch_add(1, Ordering::Relaxed) + 1
    })
}

/// Rust calls this back once a second from its own thread while the server runs. Null clears it.
#[unsafe(no_mangle)]
pub extern "C" fn probe_set_callback(callback: Option<ProbeCallback>) {
    guard((), || *CALLBACK.lock().unwrap() = callback)
}

/// Starts a tokio runtime with an HTTP server on 127.0.0.1 and a one-second ticker.
/// 0 is started, 1 is already running, -1 is a panic, -2 is the port could not be opened.
#[unsafe(no_mangle)]
pub extern "C" fn probe_start(port: u16) -> i32 {
    guard(-1, || {
        let mut server = SERVER.lock().unwrap();
        if server.is_some() {
            return 1;
        }
        let runtime = tokio::runtime::Builder::new_multi_thread()
            .worker_threads(2)
            .thread_name("rival-probe")
            .enable_all()
            .build()
            .unwrap();
        let listener = match runtime.block_on(tokio::net::TcpListener::bind(("127.0.0.1", port))) {
            Ok(listener) => listener,
            Err(e) => {
                log(&format!("probe_start: port {port} did not open: {e}"));
                return -2;
            }
        };
        let (stop, stopped) = oneshot::channel::<()>();
        let app = Router::new().route(
            "/",
            get(|| async {
                let n = REQUESTS.fetch_add(1, Ordering::Relaxed) + 1;
                format!("Hello from Rust inside SimHub. Request {n}, tick {}.\n", TICKS.load(Ordering::Relaxed))
            }),
        );
        runtime.spawn(async move {
            let _ = axum::serve(listener, app).with_graceful_shutdown(async { let _ = stopped.await; }).await;
        });
        runtime.spawn(async {
            let mut every = tokio::time::interval(Duration::from_secs(1));
            loop {
                every.tick().await;
                let tick = TICKS.fetch_add(1, Ordering::Relaxed) + 1;
                let callback = *CALLBACK.lock().unwrap();
                if let Some(callback) = callback {
                    let line = format!("tick {tick}");
                    callback(line.as_ptr(), line.len() as i32);
                    CALLBACKS.fetch_add(1, Ordering::Relaxed);
                }
            }
        });
        log(&format!("probe_start: serving on 127.0.0.1:{port}"));
        *server = Some(Server { runtime, stop });
        0
    })
}

/// Stops the server and the ticker. 0 is stopped, 1 is nothing was running.
#[unsafe(no_mangle)]
pub extern "C" fn probe_stop() -> i32 {
    guard(-1, || {
        let Some(server) = SERVER.lock().unwrap().take() else { return 1 };
        let _ = server.stop.send(());
        server.runtime.shutdown_timeout(Duration::from_secs(2));
        log("probe_stop: stopped");
        0
    })
}

#[unsafe(no_mangle)]
pub extern "C" fn probe_status() -> *mut ProbeBuffer {
    guard(std::ptr::null_mut(), || {
        buffer(format!(
            "server {}, ticks {}, callbacks {}, requests {}, pushes {}",
            if SERVER.lock().unwrap().is_some() { "running" } else { "stopped" },
            TICKS.load(Ordering::Relaxed),
            CALLBACKS.load(Ordering::Relaxed),
            REQUESTS.load(Ordering::Relaxed),
            PUSHES.load(Ordering::Relaxed),
        ))
    })
}

/// One HTTPS request through Windows' own TLS, as the RaceNet calls would make. Blocks for up to 15 seconds.
#[unsafe(no_mangle)]
pub extern "C" fn probe_https_get(url: *const u8, len: i32) -> *mut ProbeBuffer {
    guard(std::ptr::null_mut(), || {
        let url = unsafe { text(url, len) };
        buffer(https_get(&url))
    })
}

#[cfg(windows)]
fn https_get(url: &str) -> String {
    let runtime = tokio::runtime::Builder::new_current_thread().enable_all().build().unwrap();
    let answer = runtime.block_on(async {
        let client = reqwest::Client::builder().timeout(Duration::from_secs(15)).build()?;
        let response = client.get(url).send().await?;
        let status = response.status();
        let body = response.bytes().await?;
        Ok::<_, reqwest::Error>(format!("status {status}, {} bytes", body.len()))
    });
    match answer {
        Ok(line) => line,
        Err(e) => format!("failed: {e:?}"),
    }
}

#[cfg(not(windows))]
fn https_get(_url: &str) -> String {
    "not built in: the HTTPS call is Windows only".into()
}

/// A panic that `catch_unwind` stops at the boundary. Returns -1, which is the error value.
#[unsafe(no_mangle)]
pub extern "C" fn probe_panic_caught() -> i32 {
    guard(-1, || panic!("test panic, caught at the boundary"))
}

/// A panic on a thread Rust started itself. It never reaches the boundary. Returns after the thread ended.
#[unsafe(no_mangle)]
pub extern "C" fn probe_panic_thread() -> i32 {
    guard(-1, || {
        let thread = std::thread::Builder::new()
            .name("rival-probe-panic".into())
            .spawn(|| panic!("test panic on a Rust thread"))
            .unwrap();
        if thread.join().is_err() { 0 } else { 1 }
    })
}

/// A panic with no `catch_unwind`. Rust aborts the process when it reaches the `extern "C"` edge.
#[unsafe(no_mangle)]
pub extern "C" fn probe_panic_uncaught() {
    log("probe_panic_uncaught: panicking with nothing to catch it");
    panic!("test panic, not caught");
}

/// Writes through a null pointer, which Windows answers with an access violation.
#[unsafe(no_mangle)]
pub extern "C" fn probe_fault() {
    log("probe_fault: writing to address 0");
    unsafe { std::ptr::write_volatile(std::ptr::null_mut::<u32>(), 42) };
}
