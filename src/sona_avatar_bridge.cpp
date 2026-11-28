// sona_avatar_bridge.cpp - 360sona Xbox 360 Avatar Bridge for Joy Ride Turbo PC Port
// Powered by 360sona (https://360sona.com)

#include <algorithm>
#include <array>
#include <atomic>
#include <bit>
#include <chrono>
#include <cmath>
#include <condition_variable>
#include <cstdint>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <deque>
#include <filesystem>
#include <fstream>
#include <memory>
#include <mutex>
#include <string>
#include <thread>
#include <vector>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#endif

#include <sona.h>

#include <rex/kernel/object/event_object.h>
#include <rex/kernel/object/object_table.h>
#include <rex/kernel/title_runtime.h>
#include <rex/kernel/types/io.h>
#include <rex/kernel/types/status.h>
#include <rex/ppc/hook.h>

#include "generated/default/joy_ride_turbo_funcs.h"

// Exported to main.cpp for the mandatory "Powered by 360sona" in-game credit badge.
std::atomic<bool> g_jrt_sona_active{false};
std::mutex g_jrt_sona_credit_mtx;
std::string g_jrt_sona_credit_text = "Powered by 360sona";
std::string g_jrt_sona_credit_url = "https://360sona.com";

namespace {

constexpr rex::u32 kXAvatarCpuBufSize = 256u * 1024u;        // 256 KB
constexpr rex::u32 kXAvatarGpuBufSize = 1408u * 1024u;       // 1.375 MB (fits inside 1.5 MB pool slot)
constexpr rex::u32 kXAvatarPoolBlockOrig = 1024u * 1024u;    // 1 MB original slot in sub_827239A0
constexpr rex::u32 kXAvatarPoolBlockNew = 1536u * 1024u;     // 1.5 MB (+6 MB total across 12 slots)

constexpr rex::u32 kErrorSuccess = 0u;
constexpr rex::u32 kErrorIoPending = 997u;
constexpr rex::u32 kEFail = 0x80004005u;

// Xbox 360 D3DFMT_LIN_R8G8B8A8:
//   bits  0..5  = 6 (k_8_8_8_8)
//   bits  6..7  = 0 (GPUENDIAN_NONE -> memory byte order R, G, B, A matching SONA_TEX_RGBA8_SRGB)
//   bit   8     = 0 (linear, non-tiled; 256-byte row pitch aligned)
//   bits  9..16 = 0 (GPUSIGN_UNSIGNED x4)
//   bit   17    = 0 (GPUNUMFORMAT_FRACTION)
//   bits 18..29 = 0x0688 (SWIZZLE R=0, G=1, B=2, A=3)
constexpr rex::u32 kD3DFmtLinR8G8B8A8 = 6u | (0x0688u << 18);

inline rex::u32 RdU32(const rex::u8* base, rex::u32 addr) {
  rex::u32 be = 0;
  std::memcpy(&be, base + addr, 4);
  return __builtin_bswap32(be);
}

inline void WrU32(rex::u8* base, rex::u32 addr, rex::u32 val) {
  rex::u32 be = __builtin_bswap32(val);
  std::memcpy(base + addr, &be, 4);
}

inline void WrU16(rex::u8* base, rex::u32 addr, rex::u16 val) {
  rex::u16 be = __builtin_bswap16(val);
  std::memcpy(base + addr, &be, 2);
}

inline void WrF32(rex::u8* base, rex::u32 addr, float val) {
  WrU32(base, addr, std::bit_cast<rex::u32>(val));
}

inline rex::u32 AlignUp(rex::u32 v, rex::u32 align) {
  return (v + align - 1u) & ~(align - 1u);
}

// IEEE-754 binary32 -> binary16 (round-to-nearest-even, handles zero/inf/nan/subnormal).
inline rex::u16 FloatToHalf(float f) {
  rex::u32 x = std::bit_cast<rex::u32>(f);
  rex::u32 sign = (x >> 16) & 0x8000u;
  rex::u32 mant = x & 0x007FFFFFu;
  int exp = static_cast<int>((x >> 23) & 0xFFu) - 127 + 15;
  if (exp <= 0) {
    if (exp < -10) return static_cast<rex::u16>(sign);
    mant = (mant | 0x00800000u) >> (1 - exp);
    return static_cast<rex::u16>(sign | ((mant + 0x00001000u) >> 13));
  }
  if (exp >= 31) {
    if ((x & 0x7FFFFFFFu) > 0x7F800000u) return static_cast<rex::u16>(sign | 0x7E00u);  // NaN
    return static_cast<rex::u16>(sign | 0x7C00u);  // Inf
  }
  return static_cast<rex::u16>(sign | (static_cast<rex::u32>(exp) << 10) |
                               ((mant + 0x00001000u) >> 13));
}

inline float RdF32(const rex::u8* base, rex::u32 addr) {
  return std::bit_cast<float>(RdU32(base, addr));
}

// Compute bind-pose world position of joint `j` from Joy Ride Turbo's XAVATAR_SKELETON
// (96 bytes/joint, verified from sub_826158A8 & XAvatarMetadataGetHeight:
//  +0=ParentIndex (255=root), +48=LocalPosition vec4, +64=LocalRotation quat, +80=LocalScale vec4).
std::array<float, 3> ComputeSkelJointWorldPos(const rex::u8* base, rex::u32 p_joints, rex::u32 j) {
  rex::u32 chain[72]{};
  rex::u32 depth = 0;
  rex::u32 cur = j;
  while (cur < 71u && depth < 71u) {
    chain[depth++] = cur;
    rex::u32 parent = RdU32(base, p_joints + cur * 96u + 0u);
    if (parent >= 71u || parent == cur) break;
    cur = parent;
  }
  float px = 0.0f, py = 0.0f, pz = 0.0f;
  float qx = 0.0f, qy = 0.0f, qz = 0.0f, qw = 1.0f;
  float sx = 1.0f, sy = 1.0f, sz = 1.0f;
  auto quat_rot = [](float rx, float ry, float rz, float rw, float vx, float vy, float vz,
                     float& ox, float& oy, float& oz) {
    float tx = 2.0f * (ry * vz - rz * vy);
    float ty = 2.0f * (rz * vx - rx * vz);
    float tz = 2.0f * (rx * vy - ry * vx);
    ox = vx + rw * tx + (ry * tz - rz * ty);
    oy = vy + rw * ty + (rz * tx - rx * tz);
    oz = vz + rw * tz + (rx * ty - ry * tx);
  };
  for (int k = static_cast<int>(depth) - 1; k >= 0; --k) {
    rex::u32 idx = chain[k];
    rex::u32 addr = p_joints + idx * 96u;
    float lx = RdF32(base, addr + 48u) * sx;
    float ly = RdF32(base, addr + 52u) * sy;
    float lz = RdF32(base, addr + 56u) * sz;
    float rrx = RdF32(base, addr + 64u);
    float rry = RdF32(base, addr + 68u);
    float rrz = RdF32(base, addr + 72u);
    float rrw = RdF32(base, addr + 76u);
    float lsx = RdF32(base, addr + 80u);
    float lsy = RdF32(base, addr + 84u);
    float lsz = RdF32(base, addr + 88u);
    float rxv, ryv, rzv;
    quat_rot(qx, qy, qz, qw, lx, ly, lz, rxv, ryv, rzv);
    px += rxv;
    py += ryv;
    pz += rzv;
    // q = q * r
    float nqx = qw * rrx + qx * rrw + qy * rrz - qz * rry;
    float nqy = qw * rry - qx * rrz + qy * rrw + qz * rrx;
    float nqz = qw * rrz + qx * rry - qy * rrx + qz * rrw;
    float nqw = qw * rrw - qx * rrx - qy * rry - qz * rrz;
    qx = nqx; qy = nqy; qz = nqz; qw = nqw;
    if (std::fabs(lsx) > 1e-4f) sx *= lsx;
    if (std::fabs(lsy) > 1e-4f) sy *= lsy;
    if (std::fabs(lsz) > 1e-4f) sz *= lsz;
  }
  return {px, py, pz};
}

// Pack unit normal (nx, ny, nz) into Xenos vertex format (verified from dxbc_translator_fetch.cpp & recomp.125.cpp):
//   gpu_fmt == 16 (k_10_11_11 / D3DDECLTYPE_HEND3N): X:11[0..10], Y:11[11..21], Z:10[22..31] signed
//   gpu_fmt == 17 (k_11_11_10 / D3DDECLTYPE_DHEN3N): X:10[0..9],  Y:11[10..20], Z:11[21..31] signed
//   gpu_fmt == 7  (k_2_10_10_10 / D3DDECLTYPE_DEC3N): X:10[0..9], Y:10[10..19], Z:10[20..29], W:2[30..31] signed
inline rex::u32 PackNormal(float nx, float ny, float nz, rex::u32 gpu_fmt) {
  auto clamp_snorm = [](float v, int bits) -> rex::u32 {
    int max_val = (1 << (bits - 1)) - 1;
    int q = static_cast<int>(std::lround(std::clamp(v, -1.0f, 1.0f) * static_cast<float>(max_val)));
    q = std::clamp(q, -max_val, max_val);
    return static_cast<rex::u32>(q) & ((1u << bits) - 1u);
  };
  if (gpu_fmt == 17u) {
    // k_11_11_10 (X=10, Y=11, Z=11)
    return clamp_snorm(nx, 10) | (clamp_snorm(ny, 11) << 10) | (clamp_snorm(nz, 11) << 21);
  }
  if (gpu_fmt == 7u) {
    // k_2_10_10_10 (X=10, Y=10, Z=10, W=2)
    return clamp_snorm(nx, 10) | (clamp_snorm(ny, 10) << 10) | (clamp_snorm(nz, 10) << 20);
  }
  // k_10_11_11 (fmt=16, D3DDECLTYPE_HEND3N: X=11[0..10], Y=11[11..21], Z=10[22..31])
  return clamp_snorm(nx, 11) | (clamp_snorm(ny, 11) << 11) | (clamp_snorm(nz, 10) << 22);
}

// Inspect Joy Ride Turbo's own engine vertex format table at 0x82076530 for type 0x45.
rex::u32 DetectNormalGpuFormat(const rex::u8* base) {
  constexpr rex::u32 kTableBase = 0x82076530u;
  for (rex::u32 i = 0; i < 64; ++i) {
    rex::u32 entry = kTableBase + i * 20u;
    rex::u32 ty = RdU32(base, entry);
    if (ty == 0x45u) {
      rex::u32 fmt = RdU32(base, entry + 4u) & 0x3Fu;
      return fmt;
    }
    if (ty == 88u) break;
  }
  return 17u;  // k_11_11_10 fallback
}

std::filesystem::path FindExeDir() {
  namespace fs = std::filesystem;
  std::error_code ec;
#ifdef _WIN32
  wchar_t buf[MAX_PATH]{};
  DWORD n = GetModuleFileNameW(nullptr, buf, MAX_PATH);
  if (n > 0 && n < MAX_PATH) {
    fs::path exe_dir = fs::path(buf).parent_path();
    if (fs::exists(exe_dir / "sona-licence.json", ec)) return exe_dir;
  }
#endif
  fs::path cwd = fs::current_path(ec);
  if (fs::exists(cwd / "sona-licence.json", ec)) return cwd;
  return cwd;
}

std::string ReadGamertagFromIni(const std::filesystem::path& exe_dir) {
  const std::filesystem::path candidates[] = {
      exe_dir / "jrt_controls.ini",
      std::filesystem::path("jrt_controls.ini"),
  };
  for (const auto& p : candidates) {
    std::ifstream f(p);
    if (!f.is_open()) continue;
    std::string line;
    while (std::getline(f, line)) {
      if (line.rfind("avatar_gamertag=", 0) == 0) {
        std::string v = line.substr(16);
        while (!v.empty() && (v.back() == '\r' || v.back() == '\n' || v.back() == ' ')) {
          v.pop_back();
        }
        while (!v.empty() && v.front() == ' ') v.erase(v.begin());
        if (!v.empty()) return v;
      }
    }
  }
  return {};
}

void CompleteOverlapped(rex::u8* base, rex::u32 ov_addr, rex::u32 result, rex::u32 ext_err) {
  if (!ov_addr || !base) return;
  auto* ov = reinterpret_cast<rex::kernel::XOVERLAPPED*>(base + ov_addr);
  rex::kernel::XOverlappedSetExtendedError(ov, ext_err);
  rex::kernel::XOverlappedSetLength(ov, result == kErrorSuccess ? 0u : 0xFFFFFFFFu);
  rex::kernel::XOverlappedSetResult(ov, result);
  rex::kernel::X_HANDLE ev = rex::kernel::XOverlappedGetEvent(ov);
  if (ev != 0) {
    if (auto* rt = rex::kernel::GetProcessRuntime()) {
      if (auto event_obj = rt->GetObjectTable().Get<rex::kernel::EventObject>(ev)) {
        event_obj->Set();
      }
    }
  }
}

struct AssetsJob {
  std::array<uint8_t, SONA_MANIFEST_BYTES> manifest{};
  rex::u32 comp_mask = 0;
  rex::u32 flags = 0;
  rex::u32 cpu_size = 0;
  rex::u32 p_cpu_buf = 0;
  rex::u32 gpu_size = 0;
  rex::u32 p_gpu_buf = 0;
  rex::u32 p_overlapped = 0;
  rex::u32 normal_gpu_fmt = 17u;
  rex::u32 coord_sys = 0u;
  rex::u8* base = nullptr;
  // Optional sync waiter when p_overlapped == 0
  std::shared_ptr<std::mutex> sync_mtx;
  std::shared_ptr<std::condition_variable> sync_cv;
  std::shared_ptr<bool> sync_done;
  std::shared_ptr<rex::u32> sync_hr;
};

struct ActiveBuild {
  AssetsJob job;
  sona_avatar* avatar = nullptr;
  std::chrono::steady_clock::time_point started{};
};

struct PackedFaceInfo {
  int32_t tex_idx = -1;
  rex::u32 gpu_addr = 0;
  rex::u32 width = 0;
  rex::u32 height = 0;
  rex::u32 pitch = 0;
};

struct LiveAvatar {
  sona_avatar* avatar = nullptr;
  rex::u32 p_component = 0;
  rex::u32 p_cpu_buf = 0;
  rex::u32 p_gpu_buf = 0;
  rex::u8* base = nullptr;
  PackedFaceInfo face{};
  uint32_t expr_counts[3] = {14u, 5u, 14u};
  std::array<uint8_t, 5> applied_expr = {0, 0, 0, 0, 0};
  std::array<uint8_t, 5> wanted_expr = {0, 0, 0, 0, 0};
  bool dirty = false;
  bool retired = false;
};

class SonaRuntime {
 public:
  static SonaRuntime& Get() {
    static SonaRuntime inst;
    return inst;
  }

  void Start() {
    std::lock_guard<std::mutex> lock(ctrl_mtx_);
    if (running_) return;
    running_ = true;
    stop_requested_ = false;
    init_done_ = false;
    init_ok_ = false;
    worker_ = std::thread([this]() { WorkerLoop(); });
  }

  void WaitReady(int timeout_ms = 5000) {
    std::unique_lock<std::mutex> lock(ctrl_mtx_);
    init_cv_.wait_for(lock, std::chrono::milliseconds(timeout_ms),
                      [this]() { return init_done_ || !running_; });
  }

  void Stop() {
    {
      std::lock_guard<std::mutex> lock(ctrl_mtx_);
      if (!running_) return;
      stop_requested_ = true;
    }
    queue_cv_.notify_all();
    if (worker_.joinable()) {
      worker_.join();
    }
    std::lock_guard<std::mutex> lock(ctrl_mtx_);
    running_ = false;
    g_jrt_sona_active.store(false, std::memory_order_relaxed);
  }

  bool GetPlayerManifest(uint8_t out[SONA_MANIFEST_BYTES]) {
    Start();
    WaitReady(8000);
    std::lock_guard<std::mutex> lock(manifest_mtx_);
    if (!has_player_manifest_) return false;
    std::memcpy(out, player_manifest_.data(), SONA_MANIFEST_BYTES);
    return true;
  }

  bool MakeRandomManifest(rex::u32 body_mask, uint8_t out[SONA_MANIFEST_BYTES]) {
    Start();
    WaitReady(5000);
    uint64_t seed = rng_seed_.fetch_add(0x9E3779B97F4A7C15ULL, std::memory_order_relaxed);
    // Run on worker thread (sona_maker belongs to ctx owner thread).
    struct RandReq {
      rex::u32 body_mask;
      uint64_t seed;
      std::array<uint8_t, SONA_MANIFEST_BYTES> manifest{};
      bool ok = false;
      bool done = false;
      std::mutex mtx;
      std::condition_variable cv;
    };
    auto req = std::make_shared<RandReq>();
    req->body_mask = body_mask;
    req->seed = seed;
    {
      std::lock_guard<std::mutex> lock(queue_mtx_);
      if (!running_ || stop_requested_) return false;
      rand_queue_.push_back([req](sona_maker* mk) {
        bool ok = false;
        if (mk) {
          sona_random_options ro{};
          sona_random_defaults(&ro);
          if ((req->body_mask & 3u) == 1u) ro.body = 1;
          else if ((req->body_mask & 3u) == 2u) ro.body = 2;
          else ro.body = 0;
          ro.flags = SONA_RANDOM_PLAIN | SONA_RANDOM_NO_COSTUME;
          ro.require = SONA_ITEM_STOCK;
          ok = (sona_make_random(mk, req->seed, &ro, req->manifest.data(), nullptr) == SONA_OK);
        }
        {
          std::lock_guard<std::mutex> rl(req->mtx);
          req->ok = ok;
          req->done = true;
        }
        req->cv.notify_one();
      });
    }
    queue_cv_.notify_one();
    std::unique_lock<std::mutex> rl(req->mtx);
    req->cv.wait_for(rl, std::chrono::seconds(5), [&]() { return req->done; });
    if (!req->ok) return false;
    std::memcpy(out, req->manifest.data(), SONA_MANIFEST_BYTES);
    return true;
  }

  void EnqueueAssetsJob(AssetsJob job) {
    Start();
    {
      std::lock_guard<std::mutex> lock(queue_mtx_);
      assets_queue_.push_back(std::move(job));
    }
    queue_cv_.notify_one();
  }

  void RequestExpression(rex::u32 p_component, rex::u32 eyebrow, rex::u32 eye, rex::u32 mouth) {
    if (!p_component) return;
    bool notify = false;
    {
      std::lock_guard<std::mutex> lock(live_mtx_);
      for (auto& slot : live_avatars_) {
        if (slot.retired || slot.p_component != p_component || slot.face.tex_idx < 0) continue;
        const uint8_t m = (mouth < slot.expr_counts[0]) ? static_cast<uint8_t>(mouth) : 0u;
        const uint8_t eb = (eyebrow < slot.expr_counts[1]) ? static_cast<uint8_t>(eyebrow) : 0u;
        const uint8_t el = (eye < slot.expr_counts[2]) ? static_cast<uint8_t>(eye) : 0u;
        rex::u32 eye_r_raw = eye;
        if (eye_r_raw == 11u) eye_r_raw = 12u;
        else if (eye_r_raw == 12u) eye_r_raw = 11u;
        const uint8_t er = (eye_r_raw < slot.expr_counts[2]) ? static_cast<uint8_t>(eye_r_raw) : 0u;
        const std::array<uint8_t, 5> next_expr = {m, eb, eb, el, er};
        if (next_expr != slot.wanted_expr) {
          slot.wanted_expr = next_expr;
          slot.dirty = true;
          notify = true;
        }
        break;
      }
    }
    if (notify) {
      {
        std::lock_guard<std::mutex> ql(queue_mtx_);
        live_work_pending_ = true;
      }
      queue_cv_.notify_one();
    }
  }

  void RetireAvatarByCpuBuf(rex::u32 p_cpu_buf) {
    if (!p_cpu_buf) return;
    bool notify = false;
    {
      std::lock_guard<std::mutex> lock(live_mtx_);
      for (auto& slot : live_avatars_) {
        if (!slot.retired && slot.p_cpu_buf == p_cpu_buf) {
          slot.retired = true;
          slot.dirty = false;
          notify = true;
        }
      }
    }
    if (notify) {
      {
        std::lock_guard<std::mutex> ql(queue_mtx_);
        live_work_pending_ = true;
      }
      queue_cv_.notify_one();
    }
  }

  void Log(const std::string& msg) {
    if (!log_enabled_) return;
    std::lock_guard<std::mutex> lock(log_mtx_);
    if (!log_file_.is_open()) {
      auto dir = FindExeDir();
      log_file_.open(dir / "sona_bridge.log", std::ios::out | std::ios::trunc);
    }
    if (log_file_.is_open()) {
      log_file_ << msg << "\n";
      log_file_.flush();
    }
  }

 private:
  SonaRuntime() {
    const char* dbg = std::getenv("JRT_SONA_LOG");
    log_enabled_ = (dbg && std::strcmp(dbg, "1") == 0);
  }
  ~SonaRuntime() { Stop(); }

  static void DownsampleRgbaBox(const uint8_t* src, rex::u32 sw, rex::u32 sh,
                                std::vector<uint8_t>& dst) {
    const rex::u32 dw = std::max(1u, sw >> 1);
    const rex::u32 dh = std::max(1u, sh >> 1);
    dst.resize(static_cast<size_t>(dw) * dh * 4u);
    for (rex::u32 y = 0; y < dh; ++y) {
      const rex::u32 sy0 = y * 2u;
      const rex::u32 sy1 = std::min(sy0 + 1u, sh - 1u);
      for (rex::u32 x = 0; x < dw; ++x) {
        const rex::u32 sx0 = x * 2u;
        const rex::u32 sx1 = std::min(sx0 + 1u, sw - 1u);
        const uint8_t* p00 = src + (sy0 * sw + sx0) * 4u;
        const uint8_t* p10 = src + (sy0 * sw + sx1) * 4u;
        const uint8_t* p01 = src + (sy1 * sw + sx0) * 4u;
        const uint8_t* p11 = src + (sy1 * sw + sx1) * 4u;
        uint8_t* out = dst.data() + (y * dw + x) * 4u;
        for (int c = 0; c < 4; ++c) {
          out[c] = static_cast<uint8_t>((int(p00[c]) + p10[c] + p01[c] + p11[c] + 2) >> 2);
        }
      }
    }
  }

  bool PackPose(const sona_pose_data* pose, const AssetsJob& job, PackedFaceInfo& out_face,
                rex::u32& out_p_component) {
    out_face = {};
    out_p_component = 0u;
    if (!pose || !job.base || !job.p_cpu_buf || !job.p_gpu_buf) return false;

    rex::u8* base = job.base;
    const rex::u32 cpu_base = job.p_cpu_buf;
    const rex::u32 gpu_base = job.p_gpu_buf;

    // Collect drawable body meshes (skip carryable props and empty meshes).
    std::vector<uint32_t> draw_meshes;
    draw_meshes.reserve(pose->mesh_count);
    for (uint32_t i = 0; i < pose->mesh_count; ++i) {
      const auto& ms = pose->meshes[i];
      if (ms.vertex_count == 0 || ms.index_count < 3 || !ms.vertices || !ms.indices) continue;
      if (ms.palette >= 0) continue;  // skip prop meshes
      if (ms.material >= pose->material_count) continue;
      const auto& mat = pose->materials[ms.material];
      if (mat.flags & SONA_MAT_CARRYABLE) continue;
      draw_meshes.push_back(i);
    }
    if (draw_meshes.empty()) {
      Log("PackPose: 0 drawable meshes");
      return false;
    }

    // Check CPU layout budget (skeleton already sits at [0x0020 .. 0x1AD0]).
    const rex::u32 comp_off = 0x1B00u;
    const rex::u32 batches_off = AlignUp(comp_off + 52u, 16u);
    const rex::u32 batch_count = static_cast<rex::u32>(draw_meshes.size());
    const rex::u32 textures_off = AlignUp(batches_off + batch_count * 512u, 16u);
    const rex::u32 white_tex_idx = pose->texture_count;
    const rex::u32 black_tex_idx = pose->texture_count + 1u;
    const rex::u32 tex_count = pose->texture_count + 2u;
    const rex::u32 cpu_end = textures_off + tex_count * 44u;
    if (cpu_end > job.cpu_size) {
      Log("PackPose: CPU buffer overflow: need " + std::to_string(cpu_end) + " have " +
          std::to_string(job.cpu_size));
      return false;
    }

    // Zero the component/batches/textures CPU area (leaving [0x0020..0x1AD0] skeleton intact!).
    std::memset(base + cpu_base, 0, 0x20u);
    std::memset(base + cpu_base + comp_off, 0, cpu_end - comp_off);

    // Determine exact (sign_x, sign_z) axis alignment between Joy Ride Turbo's XAVATAR_SKELETON
    // (already populated at cpu_base + 0x30 by sub_826165F0) and 360sona's bind-pose mesh vertices.
    const auto resolve_joint = [](const char* name, rex::u32 fallback) -> rex::u32 {
      int32_t idx = sona_joint_find(name);
      return (idx >= 0 && idx < 71) ? static_cast<rex::u32>(idx) : fallback;
    };
    const rex::u32 j_lhip = resolve_joint("LeftUpperLeg", 2u);
    const rex::u32 j_rhip = resolve_joint("RightUpperLeg", 3u);
    const rex::u32 j_lfoot = resolve_joint("LeftFoot", 11u);
    const rex::u32 j_ltoes = resolve_joint("LeftToes", 21u);

    const rex::u32 p_joints = cpu_base + 0x30u;
    auto skel_lhip = ComputeSkelJointWorldPos(base, p_joints, j_lhip);
    auto skel_rhip = ComputeSkelJointWorldPos(base, p_joints, j_rhip);
    auto skel_lfoot = ComputeSkelJointWorldPos(base, p_joints, j_lfoot);
    auto skel_ltoes = ComputeSkelJointWorldPos(base, p_joints, j_ltoes);
    const float skel_left_dx = skel_lhip[0] - skel_rhip[0];
    const float skel_fwd_dz = skel_ltoes[2] - skel_lfoot[2];

    // Measure 360sona mesh vertex centroids for those exact joints directly from the mesh buffer.
    double jsum[71][3]{};
    double jwsum[71]{};
    for (uint32_t m_idx : draw_meshes) {
      const auto& ms = pose->meshes[m_idx];
      const auto* src = static_cast<const uint8_t*>(ms.vertices);
      for (uint32_t v = 0; v < ms.vertex_count; ++v) {
        const uint8_t* sv = src + static_cast<size_t>(v) * 76u;
        float vx, vy, vz;
        std::memcpy(&vx, sv + 0, 4);
        std::memcpy(&vy, sv + 4, 4);
        std::memcpy(&vz, sv + 8, 4);
        uint8_t j0 = sv[12] / 3u;
        uint8_t w0 = sv[16];
        if (j0 < 71u && w0 >= 128u) {
          jsum[j0][0] += vx;
          jsum[j0][1] += vy;
          jsum[j0][2] += vz;
          jwsum[j0] += 1.0;
        }
      }
    }
    auto sona_jpos = [&](rex::u32 j, int axis, float fallback) -> float {
      if (jwsum[j] > 0.5) return static_cast<float>(jsum[j][axis] / jwsum[j]);
      if (pose->view_joints) return pose->view_joints[j * 3u + axis];
      return fallback;
    };
    const float sona_left_dx = sona_jpos(j_lhip, 0, 0.1f) - sona_jpos(j_rhip, 0, -0.1f);
    const float sona_fwd_dz = sona_jpos(j_ltoes, 2, -0.1f) - sona_jpos(j_lfoot, 2, 0.0f);

    // 360sona faces -Z (left-handed: Left=+X, Forward=-Z). Match both X and Z axes to
    // Joy Ride Turbo's sub_826165F0 skeleton automatically!
    float sign_x = -1.0f;
    float sign_z = -1.0f;
    if (std::fabs(skel_left_dx) > 1e-4f && std::fabs(sona_left_dx) > 1e-4f) {
      sign_x = (skel_left_dx * sona_left_dx < 0.0f) ? -1.0f : 1.0f;
    }
    if (std::fabs(skel_fwd_dz) > 1e-4f && std::fabs(sona_fwd_dz) > 1e-4f) {
      sign_z = (skel_fwd_dz * sona_fwd_dz < 0.0f) ? -1.0f : 1.0f;
    }
    const bool flip_winding = (sign_x * sign_z) < 0.0f;

    // 1. Pack Vertex Buffer into gpuBuf (40 bytes per XAVATAR_VERTEX, 16-byte aligned).
    constexpr rex::u32 kVertexStride = 40u;
    rex::u32 gpu_cursor = 0u;
    const rex::u32 vb_start = gpu_cursor;
    std::vector<rex::u32> batch_vb_offsets(batch_count, 0u);

    for (rex::u32 b = 0; b < batch_count; ++b) {
      const auto& ms = pose->meshes[draw_meshes[b]];
      batch_vb_offsets[b] = gpu_cursor - vb_start;
      const rex::u32 bytes = ms.vertex_count * kVertexStride;
      if (gpu_cursor + bytes > job.gpu_size) {
        Log("PackPose: GPU VB overflow");
        return false;
      }
      const auto* src = static_cast<const uint8_t*>(ms.vertices);
      for (uint32_t v = 0; v < ms.vertex_count; ++v) {
        const uint8_t* sv = src + static_cast<size_t>(v) * 76u;
        const rex::u32 dst = gpu_base + gpu_cursor + v * kVertexStride;

        float px, py, pz;
        std::memcpy(&px, sv + 0, 4);
        std::memcpy(&py, sv + 4, 4);
        std::memcpy(&pz, sv + 8, 4);
        if (!std::isfinite(px)) px = 0.0f;
        if (!std::isfinite(py)) py = 0.0f;
        if (!std::isfinite(pz)) pz = 0.0f;
        WrF32(base, dst + 0u, px * sign_x);
        WrF32(base, dst + 4u, py);
        WrF32(base, dst + 8u, pz * sign_z);

        float nx = (static_cast<float>(sv[20]) / 127.5f - 1.0f) * sign_x;
        float ny = (static_cast<float>(sv[21]) / 127.5f - 1.0f);
        float nz = (static_cast<float>(sv[22]) / 127.5f - 1.0f) * sign_z;
        WrU32(base, dst + 12u, PackNormal(nx, ny, nz, job.normal_gpu_fmt));

        // Weights (UBYTE4N) at +16
        base[dst + 16u] = sv[16];
        base[dst + 17u] = sv[17];
        base[dst + 18u] = sv[18];
        base[dst + 19u] = sv[19];

        // Joint indices (UBYTE4) at +20: sona stores joint_index * 3!
        for (int k = 0; k < 4; ++k) {
          uint8_t j = sv[12 + k] / 3u;
          if (j >= 71u) j = 0u;
          base[dst + 20u + k] = j;
        }

        // Vertex color / AO (UBYTE4N) at +24
        base[dst + 24u] = sv[24];
        base[dst + 25u] = sv[25];
        base[dst + 26u] = sv[26];
        base[dst + 27u] = sv[27];

        // UV0, UV1, UV2 (FLOAT16_2 each) at +28, +32, +36
        float u0, v0, u1, v1, u2, v2;
        std::memcpy(&u0, sv + 28, 4);
        std::memcpy(&v0, sv + 32, 4);
        std::memcpy(&u1, sv + 36, 4);
        std::memcpy(&v1, sv + 40, 4);
        std::memcpy(&u2, sv + 44, 4);
        std::memcpy(&v2, sv + 48, 4);
        WrU16(base, dst + 28u, FloatToHalf(u0));
        WrU16(base, dst + 30u, FloatToHalf(v0));
        WrU16(base, dst + 32u, FloatToHalf(u1));
        WrU16(base, dst + 34u, FloatToHalf(v1));
        WrU16(base, dst + 36u, FloatToHalf(u2));
        WrU16(base, dst + 38u, FloatToHalf(v2));
      }
      gpu_cursor += bytes;
    }
    const rex::u32 vb_total_bytes = gpu_cursor - vb_start;

    // 2. Pack Index Buffer into gpuBuf (big-endian u16, 16-byte aligned).
    gpu_cursor = AlignUp(gpu_cursor, 16u);
    const rex::u32 ib_start = gpu_cursor;
    std::vector<rex::u32> batch_ib_offsets(batch_count, 0u);

    for (rex::u32 b = 0; b < batch_count; ++b) {
      const auto& ms = pose->meshes[draw_meshes[b]];
      batch_ib_offsets[b] = gpu_cursor - ib_start;
      const rex::u32 bytes = ms.index_count * 2u;
      if (gpu_cursor + bytes > job.gpu_size) {
        Log("PackPose: GPU IB overflow");
        return false;
      }
      auto safe_idx = [&](uint16_t v) -> rex::u16 {
        return (v < ms.vertex_count) ? static_cast<rex::u16>(v) : static_cast<rex::u16>(0u);
      };
      if (flip_winding) {
        for (uint32_t idx = 0; idx + 2u < ms.index_count; idx += 3u) {
          WrU16(base, gpu_base + gpu_cursor + (idx + 0u) * 2u, safe_idx(ms.indices[idx + 0u]));
          WrU16(base, gpu_base + gpu_cursor + (idx + 1u) * 2u, safe_idx(ms.indices[idx + 2u]));
          WrU16(base, gpu_base + gpu_cursor + (idx + 2u) * 2u, safe_idx(ms.indices[idx + 1u]));
        }
      } else {
        for (uint32_t idx = 0; idx < ms.index_count; ++idx) {
          WrU16(base, gpu_base + gpu_cursor + idx * 2u, safe_idx(ms.indices[idx]));
        }
      }
      gpu_cursor += bytes;
    }
    const rex::u32 ib_total_bytes = gpu_cursor - ib_start;

    // 3. Pack Textures into gpuBuf (each 4096-byte aligned, 256-byte linear row pitch!).
    // If an avatar's combined textures would exceed job.gpu_size, automatically box-downsample
    // textures > 64px by 2x (4x smaller) until everything fits with zero overflow.
    auto calc_tex_budget = [&](rex::u32 max_dim) -> rex::u32 {
      rex::u32 cur = gpu_cursor;
      for (uint32_t i = 0; i < pose->texture_count; ++i) {
        const auto& t = pose->textures[i];
        rex::u32 w = (t.format == SONA_TEX_RGBA8_SRGB && t.data && t.width > 0) ? t.width : 4u;
        rex::u32 h = (t.format == SONA_TEX_RGBA8_SRGB && t.data && t.height > 0) ? t.height : 4u;
        while ((w > max_dim || h > max_dim) && w >= 16u && h >= 16u) {
          w >>= 1;
          h >>= 1;
        }
        cur = AlignUp(cur, 4096u) + AlignUp(w * 4u, 256u) * h;
      }
      // Plus 2 fallback 4x4 textures
      cur = AlignUp(cur, 4096u) + 256u * 4u;
      cur = AlignUp(cur, 4096u) + 256u * 4u;
      return cur;
    };

    rex::u32 max_tex_dim = 512u;
    while (max_tex_dim > 64u && calc_tex_budget(max_tex_dim) > job.gpu_size) {
      max_tex_dim >>= 1;
    }

    // Identify which textures are used as intensity_tex or decal_tex, and locate the dynamic face sheet.
    // 360sona preprocesses intensity/decal textures with inverted alpha (a = 1 - opacity) and
    // premultiplied RGB for (c * tex.a + tex.rgb), whereas Xbox 360's avatar_body_opaque shader
    // expects standard alpha (0 = transparent, 255 = opaque). Convert them on pack!
    std::vector<bool> is_overlay_tex(pose->texture_count, false);
    int32_t face_tex_idx = -1;
    for (uint32_t m_idx : draw_meshes) {
      const auto& mat = pose->materials[pose->meshes[m_idx].material];
      if ((mat.flags & SONA_MAT_FACE) != 0 && mat.color_tex >= 0 &&
          static_cast<uint32_t>(mat.color_tex) < pose->texture_count && face_tex_idx < 0) {
        face_tex_idx = mat.color_tex;
      }
      if (mat.intensity_tex >= 0 && static_cast<uint32_t>(mat.intensity_tex) < pose->texture_count) {
        is_overlay_tex[mat.intensity_tex] = true;
      }
      if (mat.decal_tex >= 0 && static_cast<uint32_t>(mat.decal_tex) < pose->texture_count) {
        is_overlay_tex[mat.decal_tex] = true;
      }
    }

    auto write_tex = [&](rex::u32 tex_idx, rex::u32 w, rex::u32 h, const uint8_t* rgba_src,
                         uint32_t fill_rgba, bool convert_overlay_alpha) -> bool {
      std::vector<uint8_t> tmp_a, tmp_b;
      const uint8_t* cur_src = rgba_src;
      if (cur_src && convert_overlay_alpha) {
        const size_t px_count = static_cast<size_t>(w) * h;
        tmp_a.resize(px_count * 4u);
        for (size_t p = 0; p < px_count; ++p) {
          const uint8_t r = cur_src[p * 4u + 0u];
          const uint8_t g = cur_src[p * 4u + 1u];
          const uint8_t b = cur_src[p * 4u + 2u];
          const uint8_t inv_a = cur_src[p * 4u + 3u];
          const uint8_t a = static_cast<uint8_t>(255u - inv_a);
          if (a == 0u) {
            tmp_a[p * 4u + 0u] = 0u;
            tmp_a[p * 4u + 1u] = 0u;
            tmp_a[p * 4u + 2u] = 0u;
            tmp_a[p * 4u + 3u] = 0u;
          } else if (a == 255u) {
            tmp_a[p * 4u + 0u] = r;
            tmp_a[p * 4u + 1u] = g;
            tmp_a[p * 4u + 2u] = b;
            tmp_a[p * 4u + 3u] = 255u;
          } else {
            // Un-premultiply for clean straight-alpha lerp edges.
            tmp_a[p * 4u + 0u] = static_cast<uint8_t>(std::min<uint32_t>(255u, (uint32_t(r) * 255u + a / 2u) / a));
            tmp_a[p * 4u + 1u] = static_cast<uint8_t>(std::min<uint32_t>(255u, (uint32_t(g) * 255u + a / 2u) / a));
            tmp_a[p * 4u + 2u] = static_cast<uint8_t>(std::min<uint32_t>(255u, (uint32_t(b) * 255u + a / 2u) / a));
            tmp_a[p * 4u + 3u] = a;
          }
        }
        cur_src = tmp_a.data();
      }
      if (cur_src) {
        while ((w > max_tex_dim || h > max_tex_dim) && w >= 16u && h >= 16u) {
          DownsampleRgbaBox(cur_src, w, h, tmp_b);
          tmp_a.swap(tmp_b);
          cur_src = tmp_a.data();
          w >>= 1;
          h >>= 1;
        }
      }
      gpu_cursor = AlignUp(gpu_cursor, 4096u);
      const rex::u32 row_bytes = w * 4u;
      const rex::u32 pitch_bytes = AlignUp(row_bytes, 256u);
      const rex::u32 total_bytes = pitch_bytes * h;
      if (gpu_cursor + total_bytes > job.gpu_size) {
        Log("PackPose: GPU texture overflow at tex " + std::to_string(tex_idx));
        return false;
      }
      if (face_tex_idx >= 0 && tex_idx == static_cast<rex::u32>(face_tex_idx)) {
        out_face.tex_idx = face_tex_idx;
        out_face.gpu_addr = gpu_base + gpu_cursor;
        out_face.width = w;
        out_face.height = h;
        out_face.pitch = pitch_bytes;
      }
      rex::u8* dst_tex = base + gpu_base + gpu_cursor;
      std::memset(dst_tex, 0, total_bytes);
      if (cur_src) {
        for (rex::u32 y = 0; y < h; ++y) {
          std::memcpy(dst_tex + y * pitch_bytes, cur_src + y * row_bytes, row_bytes);
        }
      } else {
        for (rex::u32 y = 0; y < h; ++y) {
          for (rex::u32 x = 0; x < w; ++x) {
            std::memcpy(dst_tex + y * pitch_bytes + x * 4u, &fill_rgba, 4u);
          }
        }
      }
      const rex::u32 td = cpu_base + textures_off + tex_idx * 44u;
      WrU32(base, td + 0u, kD3DFmtLinR8G8B8A8);     // Format (D3DFMT_LIN_R8G8B8A8)
      WrU32(base, td + 4u, w);                       // Width
      WrU32(base, td + 8u, h);                       // Height
      WrU32(base, td + 20u, total_bytes);            // BaseSize
      WrU32(base, td + 24u, 0u);                     // MipSize
      WrU32(base, td + 28u, 1u);                     // LevelCount
      WrU32(base, td + 32u, 1u);                     // LayerCount
      WrU32(base, td + 36u, gpu_base + gpu_cursor);  // pBaseData
      WrU32(base, td + 40u, 0u);                     // pMipData
      gpu_cursor += total_bytes;
      return true;
    };

    for (uint32_t i = 0; i < pose->texture_count; ++i) {
      const auto& t = pose->textures[i];
      if (t.format != SONA_TEX_RGBA8_SRGB || !t.data || t.width == 0 || t.height == 0) {
        if (!write_tex(i, 4u, 4u, nullptr, is_overlay_tex[i] ? 0x00000000u : 0xFFFFFFFFu, false)) {
          return false;
        }
      } else {
        if (!write_tex(i, t.width, t.height, static_cast<const uint8_t*>(t.data), 0u,
                       is_overlay_tex[i])) {
          return false;
        }
      }
    }
    // Neutral white (255,255,255,255) for missing color_tex, and transparent (0,0,0,0) for missing intensity/decal.
    if (!write_tex(white_tex_idx, 4u, 4u, nullptr, 0xFFFFFFFFu, false)) return false;
    if (!write_tex(black_tex_idx, 4u, 4u, nullptr, 0x00000000u, false)) return false;

    // 4. Pack XAVATAR_BATCH structs (512 bytes each).
    rex::u32 comp_mask_union = 0u;
    for (rex::u32 b = 0; b < batch_count; ++b) {
      const auto& ms = pose->meshes[draw_meshes[b]];
      const auto& mat = pose->materials[ms.material];
      comp_mask_union |= ms.mask;

      const rex::u32 bd = cpu_base + batches_off + b * 512u;
      const bool is_transp =
          ((mat.flags & SONA_MAT_TRANSPARENT) != 0) || (ms.pass == SONA_PASS_TRANSPARENT);
      // Map all opaque meshes (including SONA_MAT_FACE, whose baked color_tex has the whole face!)
      // to Shader 0 (avatar_body_opaque), and transparent meshes to Shader 1 (avatar_body_transparent).
      WrU32(base, bd + 0u, is_transp ? 1u : 0u);

      auto write_tex_param = [&](rex::u32 slot, rex::u32 usage, int32_t tex_i, rex::u32 addr_flags) {
        const rex::u32 pd = bd + 4u + slot * 24u;
        rex::u16 resolved = (tex_i >= 0 && static_cast<uint32_t>(tex_i) < pose->texture_count)
                                ? static_cast<rex::u16>(tex_i)
                                : static_cast<rex::u16>(usage == 1u ? white_tex_idx : black_tex_idx);
        WrU32(base, pd + 0u, 1u);     // XAVATAR_SHADER_PARAM_TYPE_TEXTURE
        WrU32(base, pd + 4u, usage);  // 1=Color, 2=Intensity, 3=Decal
        WrU16(base, pd + 8u, resolved);
        WrU16(base, pd + 10u, 0u);
        WrU32(base, pd + 12u, addr_flags & 3u);
      };

      write_tex_param(0u, 1u, mat.color_tex, mat.color_addr);
      write_tex_param(1u, 2u, mat.intensity_tex, mat.intensity_addr);
      // For reflective materials, decal_tex is a matcap rather than a UV decal, so bind neutral black.
      int32_t decal_idx = (mat.flags & SONA_MAT_REFLECTIVE) ? -1 : mat.decal_tex;
      write_tex_param(2u, 3u, decal_idx, mat.decal_addr);

      // Pixel shader constants gComponentConstants[0..9] (c200..c209, Usage = 13..22).
      // 360sona already bakes CustomColor1..3 (skin, hair, clothing tints) into color_tex /
      // intensity_tex / decal_tex (sona.h: baked shaders read only params[36..39]).
      // Always pass (1,1,1,1) for k=0..2 so body skin and hair are never double-tinted
      // (which previously darkened body/hands relative to the head and crushed brown hair to black).
      for (rex::u32 k = 0; k < 10u; ++k) {
        const rex::u32 pd = bd + 4u + (3u + k) * 24u;
        WrU32(base, pd + 0u, 3u);        // XAVATAR_SHADER_PARAM_TYPE_PIXEL_CONSTANT
        WrU32(base, pd + 4u, 13u + k);   // Usage -> psParamBase + k
        float c0 = mat.params[k * 4u + 0u];
        float c1 = mat.params[k * 4u + 1u];
        float c2 = mat.params[k * 4u + 2u];
        float c3 = mat.params[k * 4u + 3u];
        if (k < 3u) {
          c0 = c1 = c2 = c3 = 1.0f;
        }
        WrF32(base, pd + 8u, c0);
        WrF32(base, pd + 12u, c1);
        WrF32(base, pd + 16u, c2);
        WrF32(base, pd + 20u, c3);
      }

      WrU32(base, bd + 484u, ms.index_count / 3u);                       // TriangleCount
      WrU32(base, bd + 488u, ms.vertex_count);                           // VertexCount
      WrU32(base, bd + 492u, ms.index_count);                            // IndexCount
      WrU32(base, bd + 496u, kVertexStride);                             // VertexStride (40)
      WrU32(base, bd + 504u, gpu_base + vb_start + batch_vb_offsets[b]); // pVertexData
      WrU32(base, bd + 508u, gpu_base + ib_start + batch_ib_offsets[b]); // pIndexData
    }

    // 5. Pack single XAVATAR_COMPONENT (52 bytes at cpu_base + comp_off).
    const rex::u32 cd = cpu_base + comp_off;
    out_p_component = cd;
    WrU32(base, cd + 0u, comp_mask_union ? comp_mask_union : 0x1FFFu);
    WrU32(base, cd + 12u, vb_total_bytes);
    WrU32(base, cd + 16u, ib_total_bytes);
    WrU32(base, cd + 20u, batch_count);
    WrU32(base, cd + 24u, tex_count);
    WrU32(base, cd + 36u, gpu_base + vb_start);
    WrU32(base, cd + 40u, gpu_base + ib_start);
    WrU32(base, cd + 44u, cpu_base + batches_off);
    WrU32(base, cd + 48u, cpu_base + textures_off);

    // 6. Pack top-level XAVATAR_ASSETS header at cpu_base + 0.
    WrU32(base, cpu_base + 0u, cpu_base + 0x20u);  // pSkeleton
    WrU32(base, cpu_base + 4u, job.comp_mask ? job.comp_mask : 0x1FFFu);
    WrU32(base, cpu_base + 8u, 1u);                // ComponentCount = 1
    WrU32(base, cpu_base + 12u, 0u);
    WrU32(base, cpu_base + 16u, cpu_base + comp_off);

    if (log_enabled_) {
      static std::atomic<int> s_logged_count{0};
      int c = s_logged_count.fetch_add(1);
      if (c < 4) {
        Log("PackPose #" + std::to_string(c) + ": batches=" + std::to_string(batch_count) +
            " tex=" + std::to_string(tex_count) + " gpu_used=" + std::to_string(gpu_cursor) +
            " cpu_used=" + std::to_string(cpu_end) + " norm_fmt=" +
            std::to_string(job.normal_gpu_fmt));
        for (rex::u32 b = 0; b < std::min<rex::u32>(batch_count, 3u); ++b) {
          const auto& mat = pose->materials[pose->meshes[draw_meshes[b]].material];
          char buf[256];
          std::snprintf(buf, sizeof(buf),
                        "  b[%u] sh=%u fl=0x%x p0=(%.2f,%.2f,%.2f,%.2f) p1=(%.2f,%.2f,%.2f,%.2f) "
                        "p2=(%.2f,%.2f,%.2f,%.2f) p9=(%.2f,%.2f,%.2f,%.2f)",
                        b, mat.shader_id, mat.flags, mat.params[0], mat.params[1], mat.params[2],
                        mat.params[3], mat.params[4], mat.params[5], mat.params[6], mat.params[7],
                        mat.params[8], mat.params[9], mat.params[10], mat.params[11],
                        mat.params[36], mat.params[37], mat.params[38], mat.params[39]);
          Log(buf);
        }
      }
    }

    return true;
  }

  void LoadInitialPlayerManifest(const std::filesystem::path& exe_dir) {
    // 1. Check <exeDir>/jrt_avatar.bin (saved by PC Builder or user).
    const std::filesystem::path bin_candidates[] = {
        exe_dir / "jrt_avatar.bin",
        std::filesystem::path("jrt_avatar.bin"),
    };
    for (const auto& p : bin_candidates) {
      std::ifstream f(p, std::ios::binary);
      if (!f.is_open()) continue;
      std::array<uint8_t, SONA_MANIFEST_BYTES> buf{};
      f.read(reinterpret_cast<char*>(buf.data()), SONA_MANIFEST_BYTES);
      if (f.gcount() == SONA_MANIFEST_BYTES) {
        sona_manifest parsed{};
        if (sona_manifest_parse(buf.data(), &parsed) == SONA_OK && parsed.valid) {
          std::lock_guard<std::mutex> lock(manifest_mtx_);
          player_manifest_ = buf;
          has_player_manifest_ = true;
          Log("Loaded player manifest from " + p.string());
          return;
        }
      }
    }

    // 2. Optional gamertag in jrt_controls.ini (avatar_gamertag=...).
    std::string gtag = ReadGamertagFromIni(exe_dir);
    if (!gtag.empty() && ctx_) {
      sona_players_config pc{};
      sona_players_defaults(&pc);
      pc.client = "joy-ride-turbo-pc-port";
      sona_players* pl = nullptr;
      if (sona_players_open(&pc, &pl) == SONA_OK && pl) {
        const char* ids[1] = {gtag.c_str()};
        if (sona_players_watch(pl, ids, 1, 10) == SONA_OK) {
          auto t0 = std::chrono::steady_clock::now();
          while (!stop_requested_) {
            sona_players_update(pl);
            sona_player_look lk{};
            if (sona_players_look(pl, gtag.c_str(), &lk) == SONA_OK) {
              if (lk.state == SONA_PLAYER_FRESH && !lk.placeholder) {
                std::lock_guard<std::mutex> lock(manifest_mtx_);
                std::memcpy(player_manifest_.data(), lk.manifest, SONA_MANIFEST_BYTES);
                has_player_manifest_ = true;
                Log("Loaded player manifest for gamertag: " + gtag);
                break;
              } else if (lk.state == SONA_PLAYER_PRIVATE || lk.state == SONA_PLAYER_NONE) {
                Log("Gamertag unavailable (" + gtag + ") state=" + std::to_string(lk.state));
                break;
              }
            }
            if (std::chrono::steady_clock::now() - t0 > std::chrono::seconds(6)) {
              Log("Gamertag lookup timed out: " + gtag);
              break;
            }
            std::this_thread::sleep_for(std::chrono::milliseconds(15));
          }
          sona_players_unwatch(pl, ids, 1);
        }
        sona_players_close(pl);
      }
      if (has_player_manifest_) return;
    }

    // 3. Fallback: deterministic plain-clothes stock starter avatar.
    if (maker_) {
      sona_random_options ro{};
      sona_random_defaults(&ro);
      ro.body = 1;
      ro.flags = SONA_RANDOM_PLAIN | SONA_RANDOM_NO_COSTUME;
      ro.require = SONA_ITEM_STOCK;
      std::array<uint8_t, SONA_MANIFEST_BYTES> buf{};
      if (sona_make_random(maker_, 0x4A525401ULL, &ro, buf.data(), nullptr) == SONA_OK) {
        std::lock_guard<std::mutex> lock(manifest_mtx_);
        player_manifest_ = buf;
        has_player_manifest_ = true;
        Log("Generated default plain-clothes player starter avatar");
      }
    }
  }

  void WorkerLoop() {
    const auto exe_dir = FindExeDir();
    const auto lic_path = exe_dir / "sona-licence.json";
    const auto cat_path = exe_dir / "data" / "sona-catalogue.bin";

    std::ifstream lf(lic_path, std::ios::binary);
    if (!lf.is_open()) {
      Log("ERROR: cannot open licence " + lic_path.string());
      MarkInitDone(false);
      return;
    }
    std::vector<uint8_t> lic((std::istreambuf_iterator<char>(lf)), {});

    sona_config cfg{};
    sona_config_defaults(&cfg);
    cfg.licence = lic.data();
    cfg.licence_len = lic.size();
    cfg.sources[0].kind = SONA_SOURCE_GATE;
    cfg.sources[0].location = nullptr;  // https://360sona.com/g
    cfg.source_count = 1;
    cfg.face_size = 256;
    cfg.max_avatars = 32;
    cfg.flags = SONA_CFG_NO_CPU_SKIN;

    sona_result r = sona_open(&cfg, &ctx_);
    if (r != SONA_OK || !ctx_) {
      Log("ERROR: sona_open failed: " + std::string(sona_result_name(r)));
      MarkInitDone(false);
      return;
    }

    // Read official credit strings from SDK.
    sona_credit credit{};
    if (sona_credit_get(ctx_, 1, &credit) == SONA_OK) {
      std::lock_guard<std::mutex> cl(g_jrt_sona_credit_mtx);
      if (credit.text && *credit.text) g_jrt_sona_credit_text = credit.text;
      if (credit.url && *credit.url) g_jrt_sona_credit_url = credit.url;
    }

    if (sona_catalogue_load(ctx_, cat_path.string().c_str(), &cat_) == SONA_OK && cat_) {
      sona_maker_create(ctx_, cat_, &maker_);
    }

    LoadInitialPlayerManifest(exe_dir);
    MarkInitDone(true);

    std::vector<ActiveBuild> active;
    active.reserve(16);

    while (!stop_requested_) {
      // Check if any live avatar has pending expression changes or retirement.
      bool has_live_work = false;
      {
        std::lock_guard<std::mutex> ll(live_mtx_);
        for (const auto& s : live_avatars_) {
          if (s.retired || s.dirty) {
            has_live_work = true;
            break;
          }
        }
      }

      // Drain random manifest requests and new asset jobs.
      std::deque<std::function<void(sona_maker*)>> rand_tasks;
      std::deque<AssetsJob> new_jobs;
      {
        std::unique_lock<std::mutex> lock(queue_mtx_);
        if (active.empty() && !has_live_work && !live_work_pending_ && rand_queue_.empty() &&
            assets_queue_.empty() && !stop_requested_) {
          queue_cv_.wait_for(lock, std::chrono::milliseconds(50));
        }
        live_work_pending_ = false;
        rand_tasks.swap(rand_queue_);
        while (!assets_queue_.empty() && active.size() < 12) {
          new_jobs.push_back(std::move(assets_queue_.front()));
          assets_queue_.pop_front();
        }
      }

      // Free any retired live avatars before adding new ones so max_avatars stays well within cap.
      {
        std::vector<sona_avatar*> to_remove;
        {
          std::lock_guard<std::mutex> ll(live_mtx_);
          for (size_t i = 0; i < live_avatars_.size();) {
            if (live_avatars_[i].retired) {
              if (live_avatars_[i].avatar) to_remove.push_back(live_avatars_[i].avatar);
              live_avatars_.erase(live_avatars_.begin() + static_cast<ptrdiff_t>(i));
            } else {
              ++i;
            }
          }
        }
        for (sona_avatar* av : to_remove) {
          sona_avatar_remove(av);
        }
      }

      for (auto& fn : rand_tasks) {
        fn(maker_);
      }

      for (auto& job : new_jobs) {
        sona_add_options ao{};
        sona_add_defaults(&ao);
        ao.clip = "still";
        ao.loop = 0;
        sona_avatar* av = nullptr;
        sona_result ar = sona_avatar_add(ctx_, job.manifest.data(), &ao, &av);
        if (ar != SONA_OK || !av) {
          Log("sona_avatar_add failed: " + std::string(sona_result_name(ar)));
          FinishJob(job, false);
        } else {
          ActiveBuild ab;
          ab.job = std::move(job);
          ab.avatar = av;
          ab.started = std::chrono::steady_clock::now();
          active.push_back(std::move(ab));
        }
      }

      // Collect dirty dynamic expression updates across all live avatars.
      struct ExprTask {
        sona_avatar* avatar = nullptr;
        rex::u32 p_component = 0;
        std::array<uint8_t, 5> expr{};
      };
      std::vector<ExprTask> expr_tasks;
      {
        std::lock_guard<std::mutex> ll(live_mtx_);
        for (auto& slot : live_avatars_) {
          if (!slot.retired && slot.dirty && slot.avatar && slot.face.tex_idx >= 0) {
            expr_tasks.push_back({slot.avatar, slot.p_component, slot.wanted_expr});
            slot.dirty = false;
          }
        }
      }
      for (const auto& et : expr_tasks) {
        sona_avatar_expression(et.avatar, et.expr.data());
      }

      if (!active.empty() || !expr_tasks.empty()) {
        sona_update(ctx_, active.empty() ? 0.0 : (1.0 / 60.0), nullptr, nullptr);
        sona_event ev{};
        while (sona_poll_event(ctx_, &ev)) {
          if (ev.type == SONA_EVENT_ERROR || ev.type == SONA_EVENT_FAILED) {
            Log("sona event type=" + std::to_string(ev.type) + " code=" + std::to_string(ev.code) +
                " msg=" + (ev.message ? ev.message : ""));
          }
        }

        // Copy re-baked 256x256 face textures straight into guest GPU memory for updated expressions.
        for (const auto& et : expr_tasks) {
          const sona_pose_data* pose = nullptr;
          if (sona_pose(et.avatar, &pose) != SONA_OK || !pose) continue;
          std::lock_guard<std::mutex> ll(live_mtx_);
          for (auto& slot : live_avatars_) {
            if (slot.retired || slot.avatar != et.avatar || slot.p_component != et.p_component) {
              continue;
            }
            if (slot.face.tex_idx >= 0 &&
                static_cast<uint32_t>(slot.face.tex_idx) < pose->texture_count && slot.base) {
              const auto& t = pose->textures[slot.face.tex_idx];
              if (t.format == SONA_TEX_RGBA8_SRGB && t.data && t.width > 0 && t.height > 0) {
                rex::u32 w = t.width;
                rex::u32 h = t.height;
                std::vector<uint8_t> tmp_a, tmp_b;
                const uint8_t* cur_src = static_cast<const uint8_t*>(t.data);
                while ((w > slot.face.width || h > slot.face.height) && w >= 16u && h >= 16u) {
                  DownsampleRgbaBox(cur_src, w, h, tmp_b);
                  tmp_a.swap(tmp_b);
                  cur_src = tmp_a.data();
                  w >>= 1;
                  h >>= 1;
                }
                if (w == slot.face.width && h == slot.face.height) {
                  rex::u8* dst_tex = slot.base + slot.face.gpu_addr;
                  const rex::u32 row_bytes = w * 4u;
                  for (rex::u32 y = 0; y < h; ++y) {
                    std::memcpy(dst_tex + y * slot.face.pitch, cur_src + y * row_bytes, row_bytes);
                  }
                  slot.applied_expr = et.expr;
                }
              }
            }
            break;
          }
        }

        auto now = std::chrono::steady_clock::now();
        for (size_t i = 0; i < active.size();) {
          auto st = sona_avatar_state_of(active[i].avatar);
          bool timed_out = (now - active[i].started) > std::chrono::seconds(18);
          if (st == SONA_AVATAR_READY) {
            const sona_pose_data* pose = nullptr;
            PackedFaceInfo face_info{};
            rex::u32 p_comp = 0u;
            bool ok = (sona_pose(active[i].avatar, &pose) == SONA_OK) &&
                      PackPose(pose, active[i].job, face_info, p_comp);
            if (ok) {
              g_jrt_sona_active.store(true, std::memory_order_relaxed);
            }
            if (ok && face_info.tex_idx >= 0 && p_comp != 0u) {
              LiveAvatar slot{};
              slot.avatar = active[i].avatar;
              slot.p_component = p_comp;
              slot.p_cpu_buf = active[i].job.p_cpu_buf;
              slot.p_gpu_buf = active[i].job.p_gpu_buf;
              slot.base = active[i].job.base;
              slot.face = face_info;
              uint32_t counts[3] = {14u, 5u, 14u};
              if (sona_avatar_expression_counts(slot.avatar, counts) == SONA_OK) {
                slot.expr_counts[0] = counts[0];
                slot.expr_counts[1] = counts[1];
                slot.expr_counts[2] = counts[2];
              }
              std::vector<sona_avatar*> evicted;
              {
                std::lock_guard<std::mutex> ll(live_mtx_);
                for (size_t k = 0; k < live_avatars_.size();) {
                  const auto& ex = live_avatars_[k];
                  if (ex.retired || ex.p_gpu_buf == slot.p_gpu_buf ||
                      ex.p_cpu_buf == slot.p_cpu_buf || ex.p_component == slot.p_component) {
                    if (ex.avatar) evicted.push_back(ex.avatar);
                    live_avatars_.erase(live_avatars_.begin() + static_cast<ptrdiff_t>(k));
                  } else {
                    ++k;
                  }
                }
                while (live_avatars_.size() >= 16u) {
                  if (live_avatars_.front().avatar) evicted.push_back(live_avatars_.front().avatar);
                  live_avatars_.erase(live_avatars_.begin());
                }
                live_avatars_.push_back(slot);
              }
              for (sona_avatar* old_av : evicted) {
                sona_avatar_remove(old_av);
              }
            } else {
              sona_avatar_remove(active[i].avatar);
            }
            FinishJob(active[i].job, ok);
            active.erase(active.begin() + static_cast<ptrdiff_t>(i));
          } else if (st == SONA_AVATAR_FAILED || timed_out) {
            Log(timed_out ? "sona avatar timed out" : "sona avatar FAILED");
            sona_avatar_remove(active[i].avatar);
            FinishJob(active[i].job, false);
            active.erase(active.begin() + static_cast<ptrdiff_t>(i));
          } else {
            ++i;
          }
        }
        if (!active.empty()) {
          std::this_thread::sleep_for(std::chrono::milliseconds(8));
        }
      }
    }

    // Fail any remaining jobs and release all live avatars on shutdown.
    for (auto& ab : active) {
      if (ab.avatar) sona_avatar_remove(ab.avatar);
      FinishJob(ab.job, false);
    }
    {
      std::vector<sona_avatar*> leftover;
      {
        std::lock_guard<std::mutex> ll(live_mtx_);
        for (auto& s : live_avatars_) {
          if (s.avatar) leftover.push_back(s.avatar);
        }
        live_avatars_.clear();
      }
      for (sona_avatar* av : leftover) {
        sona_avatar_remove(av);
      }
    }
    if (maker_) {
      sona_maker_free(maker_);
      maker_ = nullptr;
    }
    if (cat_) {
      sona_catalogue_free(cat_);
      cat_ = nullptr;
    }
    if (ctx_) {
      sona_close(ctx_);
      ctx_ = nullptr;
    }
  }

  void MarkInitDone(bool ok) {
    {
      std::lock_guard<std::mutex> lock(ctrl_mtx_);
      init_ok_ = ok;
      init_done_ = true;
    }
    init_cv_.notify_all();
  }

  void FinishJob(const AssetsJob& job, bool ok) {
    if (job.p_overlapped != 0) {
      CompleteOverlapped(job.base, job.p_overlapped, ok ? kErrorSuccess : kEFail,
                         ok ? kErrorSuccess : kEFail);
    } else if (job.sync_mtx && job.sync_cv && job.sync_done && job.sync_hr) {
      {
        std::lock_guard<std::mutex> lock(*job.sync_mtx);
        *job.sync_hr = ok ? kErrorSuccess : kEFail;
        *job.sync_done = true;
      }
      job.sync_cv->notify_one();
    }
  }

  std::mutex ctrl_mtx_;
  std::condition_variable init_cv_;
  bool running_ = false;
  std::atomic<bool> stop_requested_{false};
  bool init_done_ = false;
  bool init_ok_ = false;
  std::thread worker_;

  sona_ctx* ctx_ = nullptr;
  sona_catalogue* cat_ = nullptr;
  sona_maker* maker_ = nullptr;

  std::mutex manifest_mtx_;
  std::array<uint8_t, SONA_MANIFEST_BYTES> player_manifest_{};
  bool has_player_manifest_ = false;

  std::mutex queue_mtx_;
  std::condition_variable queue_cv_;
  bool live_work_pending_ = false;
  std::deque<AssetsJob> assets_queue_;
  std::deque<std::function<void(sona_maker*)>> rand_queue_;

  std::mutex live_mtx_;
  std::vector<LiveAvatar> live_avatars_;

  std::atomic<uint64_t> rng_seed_{0x534F4E414A525401ULL};

  bool log_enabled_ = false;
  std::mutex log_mtx_;
  std::ofstream log_file_;
};

std::atomic<rex::u32> g_avatar_coord_sys{0u};

}  // namespace

// ============================================================================
// Joy Ride Turbo XAvatar* & Avatar GPU Pool Hooks
// ============================================================================

REX_EXTERN(__imp__sub_82724968);
REX_EXTERN(__imp__sub_82615700);
REX_EXTERN(__imp__sub_82615680);
REX_EXTERN(__imp__sub_82615370);
REX_EXTERN(__imp__sub_82615408);
REX_EXTERN(__imp__sub_826154B0);
REX_EXTERN(__imp__sub_826154C0);
REX_EXTERN(__imp__sub_8261F1F8);
REX_EXTERN(__imp__sub_8261F248);
REX_EXTERN(__imp__sub_8261E138);
REX_EXTERN(__imp__sub_823A5EA8);
REX_EXTERN(__imp__sub_82723838);

// 1. Expand the avatar GPU pool block size from 1 MB to 4 MB so uncompressed RGBA8
//    360sona textures + VB/IB fit comfortably with zero overflow across all 8 race cars.
REX_HOOK_RAW(sub_82724968) {
  if (ctx.r5.u32 == kXAvatarPoolBlockOrig) {
    ctx.r5.u64 = kXAvatarPoolBlockNew;
  }
  __imp__sub_82724968(ctx, base);
}

// 2. XAvatarInitialize(r3=coordSys, r4=flags, r5=maxSimultaneous, r6=hwThread, r7=d3dDevice)
REX_HOOK_RAW(sub_82615700) {
  const rex::u32 coord_sys = ctx.r3.u32;
  const rex::u32 flags = ctx.r4.u32;
  const rex::u32 hw_thread = ctx.r6.u32;
  const rex::u32 d3d_device = ctx.r7.u32;

  g_avatar_coord_sys.store(coord_sys, std::memory_order_relaxed);
  SonaRuntime::Get().Start();
  SonaRuntime::Get().Log("XAvatarInitialize: coordSys=" + std::to_string(coord_sys) +
                         " flags=0x" + std::to_string(flags) + " d3d=" + std::to_string(d3d_device));

  // Set title globals expected by sub_82619048 (skeleton builder) and XAvatar* helpers:
  //   0x8342CCF4 = 4 (asset version/flags)
  //   0x83236FE8 = coordSys
  //   0x8342CCEC = 1 (g_bAvatarInitialized)
  WrU32(base, 0x8342CCF4u, 4u);
  WrU32(base, 0x83236FE8u, coord_sys);

  rex::i32 hr = 0;
  if (d3d_device != 0) {
    PPCContext sub_ctx = ctx;
    sub_ctx.r3.u64 = d3d_device;
    sub_82613CA8(sub_ctx, base);
    hr = sub_ctx.r3.s32;
  }

  if (hr >= 0) {
    base[0x8342CCECu] = 1u;
    if ((flags & 1u) != 0) {
      PPCContext sub_ctx = ctx;
      sub_ctx.r3.u64 = hw_thread;
      sub_826185D8(sub_ctx, base);
      sub_ctx.r3.u64 = d3d_device;
      sub_ctx.r4.u64 = flags;
      sub_82618528(sub_ctx, base);
      hr = sub_ctx.r3.s32;
      base[0x8342CCEDu] = (hr >= 0) ? 1u : 0u;
    }
  }

  ctx.r3.s64 = hr;
}

// 3. XAvatarShutdown()
REX_HOOK_RAW(sub_82615680) {
  base[0x8342CCECu] = 0u;
  base[0x8342CCEDu] = 0u;
  SonaRuntime::Get().Stop();
  __imp__sub_82615680(ctx, base);
}

// 4. XAvatarGetMetadataLocalUser(r3=userIndex, r4=pMetadata1000, r5=pOverlapped)
REX_HOOK_RAW(sub_82615370) {
  const rex::u32 p_meta = ctx.r4.u32;
  const rex::u32 p_ov = ctx.r5.u32;
  if (!p_meta || !base) {
    ctx.r3.u64 = 1627u;
    return;
  }

  uint8_t manifest[SONA_MANIFEST_BYTES]{};
  bool ok = SonaRuntime::Get().GetPlayerManifest(manifest);
  if (ok) {
    std::memcpy(base + p_meta, manifest, SONA_MANIFEST_BYTES);
  }

  if (p_ov != 0) {
    CompleteOverlapped(base, p_ov, ok ? kErrorSuccess : kEFail, ok ? kErrorSuccess : kEFail);
    ctx.r3.u64 = ok ? kErrorIoPending : 1627u;
  } else {
    ctx.r3.u64 = ok ? kErrorSuccess : 1627u;
  }
}

// 5. XAvatarGetMetadataRandom(r3=bodyTypeMask, r4=count, r5=pMetadataArray, r6=pOverlapped)
REX_HOOK_RAW(sub_82615408) {
  const rex::u32 body_mask = ctx.r3.u32;
  const rex::u32 count = ctx.r4.u32;
  const rex::u32 p_arr = ctx.r5.u32;
  const rex::u32 p_ov = ctx.r6.u32;
  if (!count || !p_arr || !base) {
    ctx.r3.u64 = 1627u;
    return;
  }

  bool ok = true;
  for (rex::u32 i = 0; i < count; ++i) {
    uint8_t manifest[SONA_MANIFEST_BYTES]{};
    if (!SonaRuntime::Get().MakeRandomManifest(body_mask, manifest)) {
      ok = false;
      break;
    }
    std::memcpy(base + p_arr + i * SONA_MANIFEST_BYTES, manifest, SONA_MANIFEST_BYTES);
  }

  if (p_ov != 0) {
    CompleteOverlapped(base, p_ov, ok ? kErrorSuccess : kEFail, ok ? kErrorSuccess : kEFail);
    ctx.r3.u64 = ok ? kErrorIoPending : 1627u;
  } else {
    ctx.r3.u64 = ok ? kErrorSuccess : 1627u;
  }
}

// 6. XAvatarMetadataGetBodyType(r3=pMetadata) -> 1 (male) or 2 (female)
REX_HOOK_RAW(sub_826154B0) {
  const rex::u32 p_meta = ctx.r3.u32;
  rex::u32 body = 1u;
  if (p_meta && base) {
    sona_manifest m{};
    if (sona_manifest_parse(base + p_meta, &m) == SONA_OK && (m.gender == 1u || m.gender == 2u)) {
      body = m.gender;
    }
  }
  ctx.r3.u64 = body;
}

// 7. XAvatarMetadataGetHeight(r3=pMetadata) -> float meters in f1
REX_HOOK_RAW(sub_826154C0) {
  const rex::u32 p_meta = ctx.r3.u32;
  float h_meters = 1.68f;
  if (p_meta && base) {
    sona_manifest m{};
    if (sona_manifest_parse(base + p_meta, &m) == SONA_OK) {
      float h_norm = std::clamp(m.height, -1.0f, 1.0f);
      float base_h = (m.gender == 2u) ? 1.60f : 1.68f;
      h_meters = base_h + h_norm * 0.14f;
    }
  }
  ctx.f1.f64 = static_cast<double>(h_meters);
}

// 8. XAvatarGetAssetsResultSize(r3=compMask, r4=pCpuSize, r5=pGpuSize) -> HRESULT
REX_HOOK_RAW(sub_8261F1F8) {
  const rex::u32 p_cpu = ctx.r4.u32;
  const rex::u32 p_gpu = ctx.r5.u32;
  if (p_cpu && base) WrU32(base, p_cpu, kXAvatarCpuBufSize);
  if (p_gpu && base) WrU32(base, p_gpu, kXAvatarGpuBufSize);
  ctx.r3.u64 = 0u;
}

// 9. XAvatarGetAssets(r3=pMetadata, r4=compMask, r5=flags, r6=cpuSize, r7=pCpuBuf,
//                     r8=gpuSize, r9=pGpuBuf, r10=pOverlapped) -> DWORD (997=IO_PENDING)
REX_HOOK_RAW(sub_8261F248) {
  const rex::u32 p_meta = ctx.r3.u32;
  const rex::u32 comp_mask = ctx.r4.u32;
  const rex::u32 flags = ctx.r5.u32;
  const rex::u32 cpu_size = ctx.r6.u32;
  const rex::u32 p_cpu_buf = ctx.r7.u32;
  const rex::u32 gpu_size = ctx.r8.u32;
  const rex::u32 p_gpu_buf = ctx.r9.u32;
  const rex::u32 p_ov = ctx.r10.u32;

  if (!p_meta || !p_cpu_buf || !p_gpu_buf || !base || cpu_size < 0x1B00u || gpu_size < 65536u) {
    if (p_ov && base) WrU32(base, p_ov + 24u, kEFail);
    ctx.r3.u64 = 1627u;
    return;
  }

  // Parse manifest for exact bodyType/height/weight and build the 71-joint XAVATAR_SKELETON
  // synchronously on the guest thread using Joy Ride Turbo's own sub_826165F0!
  sona_manifest parsed{};
  rex::u32 body_type = 1u;
  float m_height = 0.0f;
  float m_weight = 0.0f;
  if (sona_manifest_parse(base + p_meta, &parsed) == SONA_OK) {
    if (parsed.gender == 1u || parsed.gender == 2u) body_type = parsed.gender;
    m_height = parsed.height;
    m_weight = parsed.weight;
  }

  const rex::u32 p_skel = p_cpu_buf + 0x20u;
  const rex::u32 p_joints = p_cpu_buf + 0x30u;
  WrU32(base, p_skel + 0u, 0u);
  WrU32(base, p_skel + 4u, p_joints);
  {
    PPCContext skel_ctx = ctx;
    skel_ctx.r3.u64 = p_skel;
    skel_ctx.r4.u64 = body_type;
    skel_ctx.f1.f64 = static_cast<double>(m_weight);
    skel_ctx.f2.f64 = static_cast<double>(m_height);
    sub_826165F0(skel_ctx, base);
  }

  AssetsJob job;
  std::memcpy(job.manifest.data(), base + p_meta, SONA_MANIFEST_BYTES);
  job.comp_mask = comp_mask;
  job.flags = flags;
  job.cpu_size = cpu_size;
  job.p_cpu_buf = p_cpu_buf;
  job.gpu_size = gpu_size;
  job.p_gpu_buf = p_gpu_buf;
  job.p_overlapped = p_ov;
  job.normal_gpu_fmt = DetectNormalGpuFormat(base);
  job.coord_sys = g_avatar_coord_sys.load(std::memory_order_relaxed);
  job.base = base;

  if (p_ov != 0) {
    auto* ov = reinterpret_cast<rex::kernel::XOVERLAPPED*>(base + p_ov);
    rex::kernel::XOverlappedSetExtendedError(ov, 0u);
    rex::kernel::XOverlappedSetLength(ov, 0u);
    rex::kernel::XOverlappedSetResult(ov, kErrorIoPending);
    SonaRuntime::Get().EnqueueAssetsJob(std::move(job));
    ctx.r3.u64 = kErrorIoPending;
  } else {
    job.sync_mtx = std::make_shared<std::mutex>();
    job.sync_cv = std::make_shared<std::condition_variable>();
    job.sync_done = std::make_shared<bool>(false);
    job.sync_hr = std::make_shared<rex::u32>(kEFail);
    auto mtx = job.sync_mtx;
    auto cv = job.sync_cv;
    auto done = job.sync_done;
    auto hr = job.sync_hr;
    SonaRuntime::Get().EnqueueAssetsJob(std::move(job));
    std::unique_lock<std::mutex> lock(*mtx);
    cv->wait_for(lock, std::chrono::seconds(20), [&]() { return *done; });
    ctx.r3.u64 = (*done && *hr == kErrorSuccess) ? kErrorSuccess : 1627u;
  }
}

// 10. XAvatarLoadAnimation - Joy Ride Turbo drives avatars with its own racing animations.
REX_HOOK_RAW(sub_8261E138) {
  ctx.r3.u64 = kEFail;
}

// 11. Hook Joy Ride Turbo's per-batch avatar shader param binder (sub_823A5EA8) to forward
//     the live animated facial expression indices (+8084 eyebrow, +8088 eye, +8092 mouth)
//     to 360sona for dynamic cached face sheet updates.
REX_HOOK_RAW(sub_823A5EA8) {
  if (base && ctx.r3.u32 && ctx.r4.u32) {
    const rex::u32 renderer_obj = ctx.r3.u32;
    const rex::u32 p_component = ctx.r4.u32;
    const rex::u32 eyebrow = RdU32(base, renderer_obj + 8084u);
    const rex::u32 eye = RdU32(base, renderer_obj + 8088u);
    const rex::u32 mouth = RdU32(base, renderer_obj + 8092u);
    SonaRuntime::Get().RequestExpression(p_component, eyebrow, eye, mouth);
  }
  __imp__sub_823A5EA8(ctx, base);
}

// 12. Hook AvatarAssets::Release (sub_82723838) so unloaded avatars retire their live
//     360sona expression handle cleanly before pCpuBuf is freed.
REX_HOOK_RAW(sub_82723838) {
  if (base && ctx.r3.u32) {
    const rex::u32 p_cpu_buf = RdU32(base, ctx.r3.u32 + 8u);
    if (p_cpu_buf) {
      SonaRuntime::Get().RetireAvatarByCpuBuf(p_cpu_buf);
    }
  }
  __imp__sub_82723838(ctx, base);
}
