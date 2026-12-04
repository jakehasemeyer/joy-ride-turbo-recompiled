// joy_ride_turbo - ReXGlue Recompiled Project Hooks & Telemetry

#include <algorithm>
#include <array>
#include <atomic>
#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <fstream>
#include <mutex>
#include <string>
#include <string_view>
#include <thread>
#include <vector>

#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <mmsystem.h>
#endif
#if defined(__x86_64__) || defined(_M_X64) || defined(__i386__) || defined(_M_IX86)
#include <immintrin.h>
#endif

#include <rex/apu/audio_system.h>
#include <rex/logging/log_category.h>
#include <rex/ppc/hook.h>

#include "generated/default/joy_ride_turbo_funcs.h"

std::atomic<double> g_jrt_target_fps{120.0};
std::atomic<rex::apu::IAudioSystem*> g_jrt_audio_system{nullptr};
// 0 = ultra, 1 = high, 2 = medium, 3 = low
std::atomic<int> g_jrt_shadow_quality{1};
// Effective host draw resolution scale (1 = 720p, 2 = 1440p, 3 = 4K).
std::atomic<int> g_jrt_res_scale{2};
// Opt-out (JRT_NATIVE_OFFSCREEN_SCALE=1): disable scale-aware shadow cap at 4K+.
std::atomic<bool> g_jrt_native_offscreen_scale{false};

namespace {

using Clock = std::chrono::steady_clock;

struct TelemetryState {
  bool initialized = false;
  bool analyze_enabled = false;
  bool autotest_enabled = false;
  bool unlock_sync = false;
  std::string csv_path;
  std::string summary_path;
  std::ofstream csv;
  std::mutex mtx;
  std::atomic<rex::u64> frame_count{0};
  Clock::time_point start_time{};
  Clock::time_point last_swap{};
  std::vector<double> frametimes_ms;
  rex::u32 last_fb_w = 0;
  rex::u32 last_fb_h = 0;
  float const_82011150 = 0.0f;

  void EnsureInit() {
    if (initialized) return;
    initialized = true;
    if (const char* p = std::getenv("JRT_ANALYZE_CSV"); p && *p) {
      analyze_enabled = true;
      csv_path = p;
      summary_path = csv_path + ".summary.txt";
      csv.open(csv_path, std::ios::out | std::ios::trunc);
      if (csv.is_open()) {
        csv << "frame,elapsed_s,frametime_ms,inst_fps,fb_w,fb_h\n";
        csv.flush();
      }
      frametimes_ms.reserve(4096);
    }
    if (const char* a = std::getenv("JRT_AUTOTEST"); a && std::strcmp(a, "1") == 0) {
      autotest_enabled = true;
    }
    if (const char* u = std::getenv("JRT_UNLOCK_SYNC"); u && std::strcmp(u, "1") == 0) {
      unlock_sync = true;
    }
    start_time = Clock::now();
    last_swap = start_time;
  }

  void WriteSummaryLocked() {
    if (summary_path.empty() || frametimes_ms.size() < 5) return;
    std::vector<double> sorted = frametimes_ms;
    std::sort(sorted.begin(), sorted.end());
    double sum = 0.0;
    for (double v : sorted) sum += v;
    double avg = sum / static_cast<double>(sorted.size());
    auto pct = [&](double p) {
      size_t idx = static_cast<size_t>(p * static_cast<double>(sorted.size() - 1));
      return sorted[idx];
    };
    std::ofstream out(summary_path, std::ios::out | std::ios::trunc);
    if (!out.is_open()) return;
    out << "frames=" << frame_count.load() << "\n";
    out << "samples=" << sorted.size() << "\n";
    out << "avg_ms=" << avg << "\n";
    out << "avg_fps=" << (avg > 0.0 ? 1000.0 / avg : 0.0) << "\n";
    out << "min_ms=" << sorted.front() << "\n";
    out << "p50_ms=" << pct(0.50) << "\n";
    out << "p95_ms=" << pct(0.95) << "\n";
    out << "p99_ms=" << pct(0.99) << "\n";
    out << "max_ms=" << sorted.back() << "\n";
    out << "fb_w=" << last_fb_w << "\n";
    out << "fb_h=" << last_fb_h << "\n";
    out << "const_82011150=" << const_82011150 << "\n";
    out.flush();
  }
};

TelemetryState& GetTelemetry() {
  static TelemetryState state;
  return state;
}

}  // namespace

// Hook D3DDevice_SynchronizeToPresentationInterval (sub_825D2E50):
// Bypass Xbox 360 60Hz VBlank sync; our precision host frame pacer in D3DDevice_Swap
// locks cleanly to any target_fps (30, 60, 120, 144, 165, 240) or uncapped (0).
REX_DETOUR(sub_825D2E50, void, (rex::u32 device)) {
  (void)device;
  return;
}

REX_EXTERN(__imp__sub_825D2E58);
REX_EXTERN(__imp__sub_82BBAFD0);
REX_EXTERN(__imp__sub_82615700);
REX_EXTERN(__imp__sub_82390328);
REX_EXTERN(__imp__sub_8230EE60);
REX_EXTERN(__imp__sub_826F8EF0);
REX_EXTERN(__imp__sub_82392F40);
REX_EXTERN(__imp__sub_82714318);
REX_EXTERN(__imp__sub_82606458);
REX_EXTERN(__imp__sub_82BBA508);
REX_EXTERN(__imp__sub_82E5ADD8);
REX_EXTERN(__imp__sub_82E5AB90);

// Optional audio diagnostic monitor (enabled only when JRT_AUDIO_DIAG=1).
// Logs audio callback timing, skipped submits, NaN/Inf bursts, peak spikes, and silent cutouts.
struct AudioDiagState {
  bool checked = false;
  bool enabled = false;
  std::ofstream log;
  std::mutex mtx;
  Clock::time_point t0{};
  Clock::time_point last_submit{};
  rex::u64 cb_calls = 0;
  rex::u64 submits = 0;
  rex::u64 skipped_submits = 0;
  rex::u64 total_nan_frames = 0;
  rex::u64 total_inf_frames = 0;
  rex::u64 total_spike_frames = 0;
  rex::u64 total_silent_frames = 0;
  rex::u64 total_gap_over_15ms = 0;
  rex::u64 total_gap_over_40ms = 0;
  rex::u32 cur_silent_run = 0;
  rex::u32 max_silent_run = 0;
  rex::u32 cur_nan_run = 0;
  rex::u32 max_nan_run = 0;
  double max_gap_ms = 0.0;
  double max_cb_ms = 0.0;
  float global_max_abs = 0.0f;
  std::atomic<rex::u64> submits_before_cb{0};

  void EnsureInit() {
    if (checked) return;
    checked = true;
    const char* env = std::getenv("JRT_AUDIO_DIAG");
    if (!env || std::strcmp(env, "1") != 0) return;
    enabled = true;
    const char* path = std::getenv("JRT_AUDIO_DIAG_LOG");
    log.open((path && *path) ? path : "jrt_audio_diag.log", std::ios::out | std::ios::trunc);
    t0 = Clock::now();
    last_submit = t0;
    if (log.is_open()) {
      log << "=== JRT Audio Diagnostics Started ===\n";
      log.flush();
    }
  }
};

AudioDiagState& GetAudioDiag() {
  static AudioDiagState s;
  return s;
}

REX_HOOK_RAW(sub_82E5AB90) {
  auto& d = GetAudioDiag();
  d.EnsureInit();
  const rex::u32 buf_ptr = ctx.r4.u32;
  __imp__sub_82E5AB90(ctx, base);
  if (!d.enabled || !base || !buf_ptr) return;

  const auto now = Clock::now();
  rex::u32 nan_cnt = 0;
  rex::u32 inf_cnt = 0;
  float max_abs = 0.0f;
  double sum_sq = 0.0;
  constexpr size_t kSamples = 256 * 6;
  for (size_t i = 0; i < kSamples; ++i) {
    rex::u32 be = 0;
    std::memcpy(&be, base + buf_ptr + i * 4, 4);
    rex::u32 u = __builtin_bswap32(be);
    float f = 0.0f;
    std::memcpy(&f, &u, 4);
    if (std::isnan(f)) {
      ++nan_cnt;
    } else if (std::isinf(f)) {
      ++inf_cnt;
    } else {
      float a = std::fabs(f);
      if (a > max_abs) max_abs = a;
      sum_sq += static_cast<double>(f) * static_cast<double>(f);
    }
  }
  const float rms = static_cast<float>(std::sqrt(sum_sq / static_cast<double>(kSamples)));
  const bool is_silent = (nan_cnt == 0 && inf_cnt == 0 && max_abs < 1e-5f);
  const bool is_spike = (max_abs > 2.0f);

  std::lock_guard<std::mutex> lock(d.mtx);
  const double elapsed = std::chrono::duration<double>(now - d.t0).count();
  const double gap_ms = (d.submits > 0)
                            ? std::chrono::duration<double, std::milli>(now - d.last_submit).count()
                            : 0.0;
  d.last_submit = now;
  ++d.submits;
  if (gap_ms > d.max_gap_ms) d.max_gap_ms = gap_ms;
  if (gap_ms > 15.0) ++d.total_gap_over_15ms;
  if (gap_ms > 40.0) ++d.total_gap_over_40ms;
  if (max_abs > d.global_max_abs) d.global_max_abs = max_abs;

  if (nan_cnt > 0) {
    ++d.total_nan_frames;
    ++d.cur_nan_run;
    if (d.cur_nan_run > d.max_nan_run) d.max_nan_run = d.cur_nan_run;
    if (d.cur_nan_run == 1 || (d.cur_nan_run % 50) == 0) {
      d.log << "[t=" << elapsed << "s] NAN_FRAME run=" << d.cur_nan_run << " nans=" << nan_cnt
            << "/" << kSamples << " infs=" << inf_cnt << " max=" << max_abs << "\n";
      d.log.flush();
    }
  } else {
    if (d.cur_nan_run > 0) {
      d.log << "[t=" << elapsed << "s] NAN_END run=" << d.cur_nan_run << " ("
            << (d.cur_nan_run * 5.333) << " ms)\n";
      d.log.flush();
      d.cur_nan_run = 0;
    }
  }
  if (inf_cnt > 0) ++d.total_inf_frames;
  if (is_spike) {
    ++d.total_spike_frames;
    if (d.total_spike_frames <= 30 || (d.total_spike_frames % 100) == 0) {
      d.log << "[t=" << elapsed << "s] SPIKE max_abs=" << max_abs << " rms=" << rms << "\n";
    }
  }
  if (is_silent) {
    ++d.total_silent_frames;
    ++d.cur_silent_run;
    if (d.cur_silent_run > d.max_silent_run) d.max_silent_run = d.cur_silent_run;
  } else {
    if (d.cur_silent_run >= 10) {
      d.log << "[t=" << elapsed << "s] SILENT_RUN frames=" << d.cur_silent_run << " ("
            << (d.cur_silent_run * 5.333) << " ms) resumed rms=" << rms << "\n";
      d.log.flush();
    }
    d.cur_silent_run = 0;
  }
  if (gap_ms > 25.0) {
    d.log << "[t=" << elapsed << "s] SUBMIT_GAP " << gap_ms << " ms\n";
    d.log.flush();
  }
  if ((d.submits % 187) == 0) {  // ~every 1.0s
    rex::apu::AudioStats astats{};
    if (auto* apu = g_jrt_audio_system.load(std::memory_order_relaxed)) {
      astats = apu->GetStats();
    }
    d.log << "[t=" << elapsed << "s] STATS submits=" << d.submits << " skipped=" << d.skipped_submits
          << " underruns=" << astats.underruns << " q=" << astats.queued_frames
          << " lat=" << astats.latency_us << "us"
          << " nan_f=" << d.total_nan_frames << " inf_f=" << d.total_inf_frames
          << " spike_f=" << d.total_spike_frames << " silent_f=" << d.total_silent_frames
          << " cur_sil=" << d.cur_silent_run << " max_sil=" << d.max_silent_run
          << " gap>15=" << d.total_gap_over_15ms << " gap>40=" << d.total_gap_over_40ms
          << " max_gap=" << d.max_gap_ms << "ms max_cb=" << d.max_cb_ms
          << "ms rms=" << rms << " max_abs=" << max_abs << "\n";
    d.log.flush();
  }
}

REX_HOOK_RAW(sub_82E5ADD8) {
  auto& d = GetAudioDiag();
  d.EnsureInit();
  if (!d.enabled) {
    __imp__sub_82E5ADD8(ctx, base);
    return;
  }
  const auto enter = Clock::now();
  rex::u64 before = 0;
  {
    std::lock_guard<std::mutex> lock(d.mtx);
    ++d.cb_calls;
    before = d.submits;
  }
  __imp__sub_82E5ADD8(ctx, base);
  const double cb_ms = std::chrono::duration<double, std::milli>(Clock::now() - enter).count();
  std::lock_guard<std::mutex> lock(d.mtx);
  if (cb_ms > d.max_cb_ms) d.max_cb_ms = cb_ms;
  if (d.submits == before) {
    ++d.skipped_submits;
    const double elapsed = std::chrono::duration<double>(Clock::now() - d.t0).count();
    d.log << "[t=" << elapsed << "s] SKIPPED_SUBMIT cb_ms=" << cb_ms << "\n";
    d.log.flush();
  }
}

// Hook Xbox 360 2-VBlank frame waiter (sub_82390328):
// Always bypass so target_fps > 60 (120/144/165/240/uncapped) is never capped at refresh_rate / 2.
// Frame pacing is handled precisely in D3DDevice_Swap (sub_825D2E58).
REX_HOOK_RAW(sub_82390328) {
  (void)ctx;
  (void)base;
  return;
}

// Hook VBlank interrupt callback (sub_8230EE60):
// When gpu.vsync=false, ReXGlue fires VBlank callbacks at 1000 Hz, which drives Joy Ride Turbo's
// VBlank-synced Havok physics thread (sub_82513C80, runs every 2nd VBlank) at ~500 Hz instead of
// target_fps. Pace VBlank delivery to 2 * sim_fps Hz (60 Hz at 30 FPS, 240 Hz at 120 FPS,
// 288 Hz at 144 FPS) so Havok steps at exactly sim_fps Hz matching the patched 1/sim_fps timestep.
REX_HOOK_RAW(sub_8230EE60) {
  const double target_fps = g_jrt_target_fps.load(std::memory_order_relaxed);
  const double vblank_hz = 2.0 * ((target_fps > 0.0) ? target_fps : 120.0);
  const auto period = std::chrono::duration_cast<Clock::duration>(
      std::chrono::duration<double>(1.0 / vblank_hz));
  static Clock::time_point s_next_vblank{};
  auto now = Clock::now();
  if (s_next_vblank == Clock::time_point{}) {
    s_next_vblank = now + period;
  } else {
    if (now < s_next_vblank) {
      return;
    }
    s_next_vblank += period;
    if (now > s_next_vblank + period * 4) {
      s_next_vblank = now + period;
    }
  }
  __imp__sub_8230EE60(ctx, base);
}

// Hook PhysicsWorld::Step (sub_826F8EF0):
// 1. The engine's physics substepper defaults to m_fixedSubstepDt = 1/60s (+200) and computes
//    substeps = floor(dt / m_fixedSubstepDt + 0.5f). Above 60 FPS (dt < 1/60s), that rounds to
//    1 substep at 120 FPS (running kart physics at 2.0x speed) and 0 substeps at 144+ FPS
//    (freezing physics). Set m_fixedSubstepDt = clamp(frame_dt, 1/300s, 1/60s) on every step
//    so kart physics runs natively at 1 substep/frame = exact 1.00x real-time at 120/144/240 FPS
//    without ever permanently shrinking on transient tiny dt frames.
// 2. Keep the per-thread physics context (TLS slot 0x831DC8D8, +36) in sync with m_fixedSubstepDt.
//    Every kart behavior reads its dt from TLS+36; leaving it at 1/60s while Havok stepped 1/240s
//    caused guided-jump position correction (-err/dt) to explode ramp speed (73 -> 248 mph).
// 3. Scale Havok's hkpSolverInfo::m_tau (hkpWorld + 480) and its derived fields proportionally
//    to target_substep / (1/60s). Havok's Baumgarte penetration-ejection velocity scales as
//    (m_tau / m_damping) / dt; keeping the stock 60 Hz m_tau at 120-240 Hz made penetration
//    separation 2x-4x more explosive, launching karts to 190+ mph during rear-end pileups.
REX_HOOK_RAW(sub_826F8EF0) {
  if (ctx.r3.u32 != 0 && base != nullptr) {
    auto rd_u32 = [&](rex::u32 addr) -> rex::u32 {
      rex::u32 be = 0;
      std::memcpy(&be, base + addr, 4);
      return __builtin_bswap32(be);
    };
    auto rd_f32 = [&](rex::u32 addr) -> float {
      rex::u32 u = rd_u32(addr);
      float f = 0.0f;
      std::memcpy(&f, &u, 4);
      return f;
    };
    auto wr_f32 = [&](rex::u32 addr, float f) {
      rex::u32 u = 0;
      std::memcpy(&u, &f, 4);
      rex::u32 be = __builtin_bswap32(u);
      std::memcpy(base + addr, &be, 4);
    };

    constexpr float kStockSubstepDt = 1.0f / 60.0f;
    const float frame_dt = static_cast<float>(ctx.f1.f64);
    const float target_substep =
        (frame_dt > 0.0005f && frame_dt < kStockSubstepDt)
            ? std::max(frame_dt, 1.0f / 300.0f)
            : kStockSubstepDt;
    wr_f32(ctx.r3.u32 + 200, target_substep);

    // Sync Havok hkpSolverInfo::m_tau and derived fields so Baumgarte recovery rate (m_tau / dt)
    // remains invariant with stock 60 Hz Xbox 360 Havok at 120 / 144 / 165 / 240 Hz.
    const rex::u32 hkp_world = rd_u32(ctx.r3.u32 + 8);
    if (hkp_world != 0) {
      const rex::u32 solver = hkp_world + 480;
      static rex::u32 s_last_world = 0;
      static float s_base_tau = 0.6f;
      static float s_base_damp = 1.0f;
      const float cur_tau = rd_f32(solver + 4);
      const float cur_damp = rd_f32(solver + 8);
      if (hkp_world != s_last_world) {
        s_last_world = hkp_world;
        s_base_tau = cur_tau;
        s_base_damp = cur_damp;
      }
      const float tau_scale = std::clamp(target_substep * 60.0f, 0.1f, 1.0f);
      const float desired_tau = s_base_tau * tau_scale;
      // Comparing against cur_tau also catches recreated worlds reusing the same heap address.
      if (s_base_tau > 0.01f && s_base_damp > 0.01f &&
          std::fabs(cur_tau - desired_tau) > 1e-4f) {
        const float tau = desired_tau;
        const float damp = s_base_damp;
        const float ftau = tau * 0.5f;
        const float inv_damp = 1.0f / damp;
        const float tau_div_damp = tau * inv_damp;
        const float damp_div_tau = damp / tau;
        const float damp_div_ftau = damp / ftau;
        const float ftau_div_damp = ftau * inv_damp;
        wr_f32(solver + 4, tau);
        wr_f32(solver + 12, ftau);
        for (rex::u32 i = 0; i < 4; ++i) {
          wr_f32(solver + 48 + i * 4, tau_div_damp);
          wr_f32(solver + 64 + i * 4, damp_div_tau);
        }
        wr_f32(solver + 80, damp_div_tau);
        wr_f32(solver + 84, tau_div_damp);
        wr_f32(solver + 88, damp_div_ftau);
        wr_f32(solver + 92, ftau_div_damp);
      }
    }

    rex::u32 sub_be = 0;
    std::memcpy(&sub_be, base + ctx.r3.u32 + 200, 4);
    const rex::u32 tls_idx = rd_u32(0x831DC8D8);
    if (tls_idx != 0xFFFFFFFFu) {
      const rex::u64 saved_r3 = ctx.r3.u64;
      const double saved_f1 = ctx.f1.f64;
      const rex::u64 saved_lr = ctx.lr;
      ctx.r3.u64 = tls_idx;
      __imp__KeTlsGetValue(ctx, base);
      const rex::u32 tls = ctx.r3.u32;
      if (tls != 0) {
        std::memcpy(base + tls + 36, &sub_be, 4);
      }
      ctx.r3.u64 = saved_r3;
      ctx.f1.f64 = saved_f1;
      ctx.lr = saved_lr;
    }
  }
  __imp__sub_826F8EF0(ctx, base);
}

// Hook SceneRenderer::InitRenderTargets (sub_82392F40):
// 1. Switch from Xbox 360 4x MSAA 3-tile predicated tiling to the engine's native 1x MSAA
//    single-tile path (PC already renders at 2x 2560x1440 supersampled resolution).
//    Collapses ~3,930 tiled main-scene draws down to ~1,335 single-pass draws (~2x GPU CPU speedup).
// 2. Switch half-res particles from 640x360 4x MSAA EDRAM-aliased (mode 2) to native full-res
//    1x MSAA (mode 0) for sharper particles and zero 4x<->1x EDRAM ownership transfers.
// 3. Disable Xbox 360 D3D9's half-pitch 4x MSAA fast-clear trick (0x83236CF8 = 0) so
//    D3DDevice::Clear clears natively on 1x MSAA surfaces instead of triggering 15 nine-draw
//    depth+stencil EDRAM transfers (~2.77 ms GPU time saved at 1440p).
REX_HOOK_RAW(sub_82392F40) {
  static bool keep_msaa = []() {
    const char* s = std::getenv("JRT_KEEP_MSAA");
    return s && std::strcmp(s, "1") == 0;
  }();
  if (ctx.r3.u32 != 0 && base != nullptr) {
    uint32_t zero = 0;
    // Always use native full-res particles/exhaust/crate-glow/glare (mode 0); sub_82392F40
    // natively supports mode 0 for both 1x MSAA and 4x MSAA, eliminating 640x360 pixelation
    // and 2x2 EDRAM-aliased checkerboard artifacts around boost flames, glare, and item crates.
    std::memcpy(base + ctx.r3.u32 + 17448, &zero, 4);  // SceneRenderer::m_halfResMode = 0 (full-res)
    if (!keep_msaa) {
      std::memcpy(base + ctx.r3.u32 + 260, &zero, 4);  // SceneRenderer::m_msaaMode = 0 (1x MSAA)
      std::memcpy(base + 0x83236CF8, &zero, 4);        // D3D::g_Enable4xFastClear = 0 (native clear)
    }
  }
  __imp__sub_82392F40(ctx, base);
}

// Hook Shadow Map Array Texture Creator (sub_82714318) when called from
// SceneRenderer::InitRenderTargets (return address 0x8239368C).
// Stock Xbox 360 renders 3 cascades x 1344x1344, which scales to 3 x 4032x4032 at 4K (3x3).
// Overrides both the array texture dimensions/slice count and SceneRenderer's m_shadowMapSize
// (+13900) / m_shadowCascadeCount (+13904) fields cleanly for native PC Shadow Quality tiers.
REX_HOOK_RAW(sub_82714318) {
  if (ctx.lr == 0x8239368Cu && ctx.r31.u32 != 0 && base != nullptr) {
    const int q = g_jrt_shadow_quality.load(std::memory_order_relaxed);
    const int scale = std::max(1, g_jrt_res_scale.load(std::memory_order_relaxed));
    const bool native_scale = g_jrt_native_offscreen_scale.load(std::memory_order_relaxed);
    rex::u32 shadow_size = 0;
    rex::u32 cascades = 0;
    if (!native_scale && scale >= 3) {
      // Selective shadow resolution scaling at 4K (3x3) and above: keeps host shadow maps at
      // crisp PC resolutions (3072^2 Ultra, 2304^2 High, 1536^2 Medium, 1152^2 Low) instead of
      // overscaling to 4032^2 / 3072^2. At High (768px guest = 480 EDRAM tiles), shadow cascades
      // also stay completely below Main Color (base tile 720), eliminating a cross-RT transfer.
      switch (q) {
        case 0:  // ultra: 1024 guest -> 3072x3072 x 3 host
          shadow_size = 1024;
          cascades = 3;
          break;
        case 1:  // high: 768 guest -> 2304x2304 x 3 host
          shadow_size = 768;
          cascades = 3;
          break;
        case 2:  // medium: 512 guest -> 1536x1536 x 2 host
          shadow_size = 512;
          cascades = 2;
          break;
        case 3:  // low: 384 guest -> 1152x1152 x 2 host
          shadow_size = 384;
          cascades = 2;
          break;
        default:
          break;
      }
    } else {
      switch (q) {
        case 1:  // high: 1024x1024 x 3 (2048^2 @ 1440p, 1024^2 @ 720p)
          shadow_size = 1024;
          cascades = 3;
          break;
        case 2:  // medium: 768x768 x 2 (1536^2 @ 1440p)
          shadow_size = 768;
          cascades = 2;
          break;
        case 3:  // low: 512x512 x 2 (1024^2 @ 1440p)
          shadow_size = 512;
          cascades = 2;
          break;
        default:  // 0 = ultra (stock 1344x1344 x 3)
          break;
      }
    }
    if (shadow_size > 0 && cascades > 0) {
      ctx.r5.u64 = shadow_size;
      ctx.r6.u64 = shadow_size;
      ctx.r7.u64 = cascades;
      const rex::u32 size_be = __builtin_bswap32(shadow_size);
      const rex::u32 casc_be = __builtin_bswap32(cascades);
      std::memcpy(base + ctx.r31.u32 + 13900, &size_be, 4);
      std::memcpy(base + ctx.r31.u32 + 13904, &casc_be, 4);
    }
  }
  __imp__sub_82714318(ctx, base);
}

// XAvatarInitialize (sub_82615700) is hooked in sona_avatar_bridge.cpp (360sona SDK).

// Hook D3DDevice_Swap (sub_825D2E58) for precision frame pacing & optional frametime telemetry.
REX_HOOK_RAW(sub_825D2E58) {
  auto& t = GetTelemetry();
  t.EnsureInit();

  const rex::u32 front_buffer = ctx.r4.u32;
  if (t.analyze_enabled && front_buffer != 0 && base != nullptr) {
    // Xbox 360 D3DTexture has 6-dword GPU texture fetch constant starting at +0x20.
    // Dword 2 (+0x28): bits 0..12 = width - 1, bits 13..25 = height - 1.
    rex::u32 raw_size = 0;
    std::memcpy(&raw_size, base + front_buffer + 0x2C, sizeof(raw_size));
    rex::u32 size_dw = __builtin_bswap32(raw_size);
    rex::u32 w = (size_dw & 0x1FFF) + 1;
    rex::u32 h = ((size_dw >> 13) & 0x1FFF) + 1;
    rex::u32 raw_dt = 0;
    std::memcpy(&raw_dt, base + 0x82011150, sizeof(raw_dt));
    raw_dt = __builtin_bswap32(raw_dt);
    float dt_val = 0.0f;
    std::memcpy(&dt_val, &raw_dt, sizeof(dt_val));
    std::lock_guard<std::mutex> lock(t.mtx);
    t.last_fb_w = w;
    t.last_fb_h = h;
    t.const_82011150 = dt_val;
  }

  __imp__sub_825D2E58(ctx, base);

  // Precision host frame pacer aligned with the patched simulation timestep.
  // Uses Windows high-resolution waitable timer (0.5ms precision, zero global timer-tick penalty)
  // + _mm_pause() final spin so 120/144/165/240 FPS stays rock-solid with minimal CPU usage.
  if (!t.unlock_sync) {
    const double target_fps = g_jrt_target_fps.load(std::memory_order_relaxed);
    if (target_fps > 0.0) {
      using Duration = std::chrono::steady_clock::duration;
      const auto frame_period = std::chrono::duration_cast<Duration>(
          std::chrono::duration<double>(1.0 / target_fps));
      static Clock::time_point s_next_present{};
      auto now = Clock::now();
      if (s_next_present == Clock::time_point{} || now > s_next_present + frame_period * 2) {
        s_next_present = now + frame_period;
      } else {
#ifdef _WIN32
        struct WinHighResPacer {
          HANDLE timer = nullptr;
          bool time_period_set = false;
          WinHighResPacer() {
#ifndef CREATE_WAITABLE_TIMER_HIGH_RESOLUTION
            constexpr DWORD kHighResFlag = 0x00000002;
#else
            constexpr DWORD kHighResFlag = CREATE_WAITABLE_TIMER_HIGH_RESOLUTION;
#endif
            timer = CreateWaitableTimerExW(nullptr, nullptr, kHighResFlag, TIMER_ALL_ACCESS);
            if (!timer) {
              timeBeginPeriod(1);
              time_period_set = true;
            }
          }
          ~WinHighResPacer() {
            if (timer) CloseHandle(timer);
            if (time_period_set) timeEndPeriod(1);
          }
          void SleepUntil(Clock::time_point deadline) const {
            const auto rem = deadline - Clock::now();
            if (rem <= Duration::zero()) return;
            if (timer) {
              const auto ns = std::chrono::duration_cast<std::chrono::nanoseconds>(rem).count();
              const LONGLONG ticks_100ns = ns / 100;
              if (ticks_100ns > 0) {
                LARGE_INTEGER due{};
                due.QuadPart = -ticks_100ns;
                if (SetWaitableTimer(timer, &due, 0, nullptr, nullptr, FALSE)) {
                  WaitForSingleObject(timer, INFINITE);
                }
              }
            } else {
              std::this_thread::sleep_until(deadline);
            }
          }
        };
        static WinHighResPacer s_pacer;
        constexpr auto kSpinMargin = std::chrono::microseconds(450);
        if (s_next_present > now + kSpinMargin) {
          s_pacer.SleepUntil(s_next_present - kSpinMargin);
        }
#else
        constexpr auto kSpinMargin = std::chrono::microseconds(600);
        if (s_next_present > now + kSpinMargin) {
          std::this_thread::sleep_until(s_next_present - kSpinMargin);
        }
#endif
        while (Clock::now() < s_next_present) {
#if defined(__x86_64__) || defined(_M_X64) || defined(__i386__) || defined(_M_IX86)
          _mm_pause();
#else
          std::this_thread::yield();
#endif
        }
        s_next_present += frame_period;
      }
    }
  }

  const rex::u64 frame = ++t.frame_count;
  if (t.analyze_enabled) {
    auto now = Clock::now();
    std::lock_guard<std::mutex> lock(t.mtx);
    double dt_ms = std::chrono::duration<double, std::milli>(now - t.last_swap).count();
    double elapsed_s = std::chrono::duration<double>(now - t.start_time).count();
    t.last_swap = now;
    if (frame > 5 && dt_ms > 0.01 && dt_ms < 5000.0) {
      t.frametimes_ms.push_back(dt_ms);
    }
    if (t.csv.is_open()) {
      t.csv << frame << "," << elapsed_s << "," << dt_ms << ","
            << (dt_ms > 0.0 ? 1000.0 / dt_ms : 0.0) << "," << t.last_fb_w << ","
            << t.last_fb_h << "\n";
      if ((frame % 30) == 0) {
        t.csv.flush();
        t.WriteSummaryLocked();
      }
    }
  }
}

// Controller button/trigger remapper driven by JRT_PAD_MAP env var or jrt_controls.ini.
// Format: comma-separated LOGICAL=PHYSICAL pairs (e.g. "RT=A,LT=X,X=B,B=RB,A=RT").
struct PadRemapTable {
  enum Slot : int {
    kDPadUp = 0,
    kDPadDown,
    kDPadLeft,
    kDPadRight,
    kStart,
    kBack,
    kLS,
    kRS,
    kLB,
    kRB,
    kA,
    kB,
    kX,
    kY,
    kLT,
    kRT,
    kCount
  };
  std::array<int, kCount> src_for_logical{};
  bool active = false;

  static int ParseToken(std::string_view tok) {
    if (tok == "DUP") return kDPadUp;
    if (tok == "DDOWN") return kDPadDown;
    if (tok == "DLEFT") return kDPadLeft;
    if (tok == "DRIGHT") return kDPadRight;
    if (tok == "START") return kStart;
    if (tok == "BACK") return kBack;
    if (tok == "LS") return kLS;
    if (tok == "RS") return kRS;
    if (tok == "LB") return kLB;
    if (tok == "RB") return kRB;
    if (tok == "A") return kA;
    if (tok == "B") return kB;
    if (tok == "X") return kX;
    if (tok == "Y") return kY;
    if (tok == "LT") return kLT;
    if (tok == "RT") return kRT;
    return -1;
  }

  static rex::u16 SlotBit(int slot) {
    static constexpr rex::u16 kBits[14] = {
        0x0001, 0x0002, 0x0004, 0x0008, 0x0010, 0x0020, 0x0040,
        0x0080, 0x0100, 0x0200, 0x1000, 0x2000, 0x4000, 0x8000,
    };
    return (slot >= 0 && slot < 14) ? kBits[slot] : 0;
  }

  void Init() {
    for (int i = 0; i < kCount; ++i) src_for_logical[i] = i;
    std::string spec;
    if (const char* env = std::getenv("JRT_PAD_MAP"); env && *env) {
      spec = env;
    } else {
      std::ifstream f("jrt_controls.ini");
      std::string line;
      while (std::getline(f, line)) {
        if (line.rfind("pad_map=", 0) == 0) {
          spec = line.substr(8);
          while (!spec.empty() && (spec.back() == '\r' || spec.back() == '\n' || spec.back() == ' '))
            spec.pop_back();
          break;
        }
      }
    }
    if (spec.empty()) return;
    size_t pos = 0;
    while (pos <= spec.size()) {
      size_t comma = spec.find(',', pos);
      std::string_view part = (comma == std::string::npos)
                                  ? std::string_view(spec).substr(pos)
                                  : std::string_view(spec).substr(pos, comma - pos);
      pos = (comma == std::string::npos) ? spec.size() + 1 : comma + 1;
      size_t eq = part.find('=');
      if (eq == std::string_view::npos) continue;
      int logical = ParseToken(part.substr(0, eq));
      int physical = ParseToken(part.substr(eq + 1));
      if (logical >= 0 && physical >= 0) {
        src_for_logical[logical] = physical;
        if (logical != physical) active = true;
      }
    }
  }

  void Apply(rex::u16& buttons, rex::u8& lt, rex::u8& rt) const {
    if (!active) return;
    auto read_analog = [&](int slot) -> rex::u8 {
      if (slot == kLT) return lt;
      if (slot == kRT) return rt;
      return (buttons & SlotBit(slot)) ? 255 : 0;
    };
    auto read_digital = [&](int slot) -> bool {
      if (slot == kLT) return lt > 40;
      if (slot == kRT) return rt > 40;
      return (buttons & SlotBit(slot)) != 0;
    };
    rex::u16 out_buttons = buttons & static_cast<rex::u16>(0x0C00);  // preserve guide/reserved
    for (int i = 0; i < 14; ++i) {
      if (read_digital(src_for_logical[i])) out_buttons |= SlotBit(i);
    }
    const rex::u8 out_lt = read_analog(src_for_logical[kLT]);
    const rex::u8 out_rt = read_analog(src_for_logical[kRT]);
    buttons = out_buttons;
    lt = out_lt;
    rt = out_rt;
  }
};

const PadRemapTable& GetPadRemap() {
  static PadRemapTable table = []() {
    PadRemapTable t;
    t.Init();
    return t;
  }();
  return table;
}

std::string SanitizePlayerName(std::string s) {
  auto is_space = [](unsigned char c) { return c == ' ' || c == '\t' || c == '\r' || c == '\n'; };
  while (!s.empty() && is_space(static_cast<unsigned char>(s.back()))) s.pop_back();
  size_t lead = 0;
  while (lead < s.size() && is_space(static_cast<unsigned char>(s[lead]))) ++lead;
  if (lead > 0) s.erase(0, lead);
  std::string clean;
  clean.reserve(std::min<size_t>(s.size(), 15));
  for (unsigned char c : s) {
    if (c >= 0x20 && c <= 0x7E) {
      clean.push_back(static_cast<char>(c));
      if (clean.size() >= 15) break;
    }
  }
  return clean;
}

std::string LoadCustomPlayerName() {
  if (const char* env = std::getenv("JRT_PLAYER_NAME"); env && *env) {
    return SanitizePlayerName(env);
  }
  std::vector<std::string> candidates;
#ifdef _WIN32
  char exe_buf[MAX_PATH] = {};
  DWORD len = GetModuleFileNameA(nullptr, exe_buf, MAX_PATH);
  if (len > 0 && len < MAX_PATH) {
    std::string exe_dir(exe_buf, len);
    size_t slash = exe_dir.find_last_of("\\/");
    if (slash != std::string::npos) {
      candidates.push_back(exe_dir.substr(0, slash + 1) + "jrt_controls.ini");
    }
  }
#endif
  candidates.emplace_back("jrt_controls.ini");
  for (const std::string& path : candidates) {
    std::ifstream f(path);
    if (!f.is_open()) continue;
    std::string line;
    while (std::getline(f, line)) {
      if (line.rfind("player_name=", 0) == 0) {
        std::string name = SanitizePlayerName(line.substr(12));
        if (!name.empty()) return name;
      }
    }
  }
  return {};
}

const std::string& GetCustomPlayerName() {
  static const std::string name = LoadCustomPlayerName();
  return name;
}

// Exported to main.cpp for startup configuration logging.
std::string GetJrtPlayerNameForLog() {
  const auto& custom = GetCustomPlayerName();
  return custom.empty() ? std::string("User") : custom;
}

// Hook XamUserGetName wrapper (sub_82606458) to apply custom in-game racer name
// without changing the XAM profile save directory path.
REX_HOOK_RAW(sub_82606458) {
  const rex::u32 user_index = ctx.r3.u32;
  const rex::u32 buf_ptr = ctx.r4.u32;
  const rex::u32 buf_len = ctx.r5.u32;
  __imp__sub_82606458(ctx, base);
  if (ctx.r3.u32 == 0 && user_index == 0 && buf_ptr != 0 && buf_len > 0 && base != nullptr) {
    const auto& custom = GetCustomPlayerName();
    if (!custom.empty()) {
      const size_t max_chars = std::min<size_t>(buf_len - 1, 15);
      const size_t n = std::min<size_t>(custom.size(), max_chars);
      std::memcpy(base + buf_ptr, custom.data(), n);
      base[buf_ptr + n] = '\0';
    }
  }
}

// Hook XUserGetSigninInfo wrapper (sub_82BBA508) to populate X_USER_SIGNIN_INFO::name (+0x18).
REX_HOOK_RAW(sub_82BBA508) {
  const rex::u32 user_index = ctx.r3.u32;
  const rex::u32 info_ptr = ctx.r5.u32;
  __imp__sub_82BBA508(ctx, base);
  if (ctx.r3.u32 == 0 && user_index == 0 && info_ptr != 0 && base != nullptr) {
    const auto& custom = GetCustomPlayerName();
    if (!custom.empty()) {
      std::memset(base + info_ptr + 0x18, 0, 16);
      const size_t n = std::min<size_t>(custom.size(), 15);
      std::memcpy(base + info_ptr + 0x18, custom.data(), n);
    }
  }
}

// Hook XInputGetState (sub_82BBAFD0) for controller button/trigger remapping & optional autotest.
REX_HOOK_RAW(sub_82BBAFD0) {
  auto& t = GetTelemetry();
  t.EnsureInit();

  const rex::u32 user_index = ctx.r3.u32;
  const rex::u32 state_ptr = ctx.r4.u32;

  __imp__sub_82BBAFD0(ctx, base);

  if (ctx.r3.u32 == 0 && user_index == 0 && state_ptr != 0 && base != nullptr) {
    const auto& remap = GetPadRemap();
    if (remap.active) {
      rex::u16 btn_be = 0;
      std::memcpy(&btn_be, base + state_ptr + 4, sizeof(btn_be));
      rex::u16 buttons = __builtin_bswap16(btn_be);
      rex::u8 lt = base[state_ptr + 6];
      rex::u8 rt = base[state_ptr + 7];
      remap.Apply(buttons, lt, rt);
      btn_be = __builtin_bswap16(buttons);
      std::memcpy(base + state_ptr + 4, &btn_be, sizeof(btn_be));
      base[state_ptr + 6] = lt;
      base[state_ptr + 7] = rt;
    }
  }

  if (t.autotest_enabled && user_index == 0 && state_ptr != 0 && base != nullptr) {
    // Only inject synthetic A button presses after the title screen appears.
    double elapsed_s = std::chrono::duration<double>(Clock::now() - t.start_time).count();
    static rex::u32 s_packet = 1000;
    rex::u16 buttons = 0;

    // 19s: Press A on Title Screen ("A Start")
    // 24s: Press A on any profile/save prompt
    if ((elapsed_s >= 19.0 && elapsed_s < 19.6) ||
        (elapsed_s >= 24.0 && elapsed_s < 24.6)) {
      buttons = 0x1000;  // XINPUT_GAMEPAD_A
    }

    static bool want_race = []() {
      const char* r = std::getenv("JRT_AUTOTEST_RACE");
      return r && std::strcmp(r, "1") == 0;
    }();
    if (want_race) {
      // Navigate menus into a race after garage settles
      if ((elapsed_s >= 32.0 && elapsed_s < 32.5) ||
          (elapsed_s >= 35.0 && elapsed_s < 35.5) ||
          (elapsed_s >= 38.0 && elapsed_s < 38.5) ||
          (elapsed_s >= 41.0 && elapsed_s < 41.5)) {
        buttons = 0x1000;  // XINPUT_GAMEPAD_A
      }
    }

    static bool want_drive = []() {
      const char* d = std::getenv("JRT_AUTOTEST_DRIVE");
      return d && std::strcmp(d, "1") == 0;
    }();
    rex::u8 right_trigger = 0;
    rex::i16 thumb_lx = 0;
    if (want_drive && elapsed_s >= 53.0) {
      right_trigger = 0xFF;
      // Gentle steering oscillation later in the straightaway to keep moving through turns.
      if (elapsed_s >= 66.0 && elapsed_s < 68.5) {
        thumb_lx = 10000;
      } else if (elapsed_s >= 68.5 && elapsed_s < 70.5) {
        thumb_lx = -8000;
      }
    }

    if (buttons != 0 || right_trigger != 0) {
      // Ensure return status is ERROR_SUCCESS (0) and write big-endian XINPUT_STATE.
      ctx.r3.u64 = 0;
      rex::u32 pkt_be = __builtin_bswap32(++s_packet);
      rex::u16 btn_be = __builtin_bswap16(buttons);
      rex::u16 lx_be = __builtin_bswap16(static_cast<rex::u16>(thumb_lx));
      std::memcpy(base + state_ptr + 0, &pkt_be, sizeof(pkt_be));
      std::memcpy(base + state_ptr + 4, &btn_be, sizeof(btn_be));
      base[state_ptr + 6] = 0;
      base[state_ptr + 7] = right_trigger;
      std::memcpy(base + state_ptr + 8, &lx_be, sizeof(lx_be));
    }
  }
}
