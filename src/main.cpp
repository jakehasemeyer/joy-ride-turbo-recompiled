// joy_ride_turbo - ReXGlue Recompiled PC Port

#include <algorithm>
#include <atomic>
#include <bit>
#include <cstdlib>
#include <cstring>
#include <filesystem>
#include <fstream>
#include <memory>
#include <mutex>
#include <string>
#include <vector>
#ifdef _WIN32
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#endif

#include <imgui.h>
#include <rex/app/title_app.h>
#include <rex/apu/audio_system.h>
#include <rex/gpu/graphics_system.h>
#include <rex/kernel/title_runtime.h>
#include <rex/logging/log_category.h>
#include <rex/settings_registry.h>
#include <rex/ui/style.h>
#include <rex/ui/ui_system.h>
#include <rex/xam/achievement_manager.h>

#include "generated/default/joy_ride_turbo_init.h"
#include "xbox360_achievement_toast.h"

extern std::atomic<double> g_jrt_target_fps;
extern std::atomic<rex::apu::IAudioSystem*> g_jrt_audio_system;
extern std::atomic<int> g_jrt_shadow_quality;
extern std::atomic<int> g_jrt_res_scale;
extern std::atomic<bool> g_jrt_native_offscreen_scale;
extern std::atomic<bool> g_jrt_sona_active;
extern std::mutex g_jrt_sona_credit_mtx;
extern std::string g_jrt_sona_credit_text;
extern std::string g_jrt_sona_credit_url;
extern std::string GetJrtPlayerNameForLog();

namespace {

// Subtle, non-interactive bottom-right attribution badge required by 360sona Terms.
class SonaCreditBadge final : public rex::ui::DialogBase {
 public:
  bool Draw(ImGuiIO& io) override {
    if (!g_jrt_sona_active.load(std::memory_order_relaxed)) {
      return true;
    }
    std::string label;
    {
      std::lock_guard<std::mutex> lock(g_jrt_sona_credit_mtx);
      label = g_jrt_sona_credit_text + "  |  360sona.com";
    }
    const ImGuiWindowFlags flags =
        ImGuiWindowFlags_NoDecoration | ImGuiWindowFlags_NoInputs |
        ImGuiWindowFlags_NoNav | ImGuiWindowFlags_NoMove |
        ImGuiWindowFlags_NoSavedSettings | ImGuiWindowFlags_NoFocusOnAppearing |
        ImGuiWindowFlags_AlwaysAutoResize;
    const float margin = 12.0f;
    ImGui::SetNextWindowPos(
        ImVec2(io.DisplaySize.x - margin, io.DisplaySize.y - margin),
        ImGuiCond_Always, ImVec2(1.0f, 1.0f));
    ImGui::SetNextWindowBgAlpha(0.55f);
    ImGui::PushStyleVar(ImGuiStyleVar_WindowRounding, 6.0f);
    ImGui::PushStyleVar(ImGuiStyleVar_WindowPadding, ImVec2(8.0f, 4.0f));
    ImGui::PushStyleVar(ImGuiStyleVar_WindowBorderSize, 0.0f);
    if (ImGui::Begin("##360sona_credit", nullptr, flags)) {
      ImGui::TextColored(ImVec4(0.92f, 0.96f, 0.90f, 0.85f), "%s", label.c_str());
    }
    ImGui::End();
    ImGui::PopStyleVar(3);
    return true;
  }
};

// Verified 1/30s (0x3D088889) simulation, timer, and physics timestep constants
// across Joy Ride Turbo's Xbox 360 binary (Title ID 5841125E). All 22 code-referenced sites.
constexpr rex::u32 kGuestTimestepAddrs[] = {
    0x82002668, 0x8200286C, 0x82008158, 0x8200823C, 0x82008414,
    0x8200A400, 0x8200BBB0, 0x8200C010, 0x8200D0E8, 0x8200FD50,
    0x82011150, 0x82012A40, 0x82012B28, 0x82012CA0, 0x82012D88,
    0x82019BA8, 0x8201CF1C, 0x8201FABC, 0x8202B558, 0x8202C568,
    0x8202D390, 0x8202D860,
};
constexpr rex::u32 kOriginalDt30Bits = 0x3D088889;

std::filesystem::path FindDefaultGameRoot() {
  namespace fs = std::filesystem;
  std::vector<fs::path> bases;
#ifdef _WIN32
  wchar_t exe_buf[MAX_PATH] = {};
  DWORD len = GetModuleFileNameW(nullptr, exe_buf, MAX_PATH);
  if (len > 0 && len < MAX_PATH) {
    bases.push_back(fs::path(exe_buf).parent_path());
  }
#endif
  std::error_code ec;
  if (auto cwd = fs::current_path(ec); !ec && !cwd.empty()) {
    bases.push_back(cwd);
  }
  for (const auto& base : bases) {
    fs::path dir = base;
    for (int depth = 0; depth <= 6 && !dir.empty(); ++depth) {
      for (const char* sub : {"extracted", "game"}) {
        fs::path candidate = dir / sub;
        if (fs::exists(candidate / "default.xex", ec)) {
          return candidate;
        }
      }
      fs::path parent = dir.parent_path();
      if (parent == dir) break;
      dir = parent;
    }
  }
  return {};
}

struct SavedGraphicsConfig {
  std::string target_fps;
  std::string res_scale;
  std::string gpu_backend;
  std::string fxaa_mode;
  std::string shadow_quality;
  bool has_keep_msaa = false;
  bool keep_msaa = false;
};

SavedGraphicsConfig LoadSavedGraphicsConfig() {
  namespace fs = std::filesystem;
  SavedGraphicsConfig cfg;
  std::vector<fs::path> candidates;
#ifdef _WIN32
  wchar_t exe_buf[MAX_PATH] = {};
  DWORD len = GetModuleFileNameW(nullptr, exe_buf, MAX_PATH);
  if (len > 0 && len < MAX_PATH) {
    candidates.push_back(fs::path(exe_buf).parent_path() / "jrt_controls.ini");
  }
#endif
  candidates.emplace_back("jrt_controls.ini");
  auto trim = [](std::string s) {
    while (!s.empty() && (s.back() == '\r' || s.back() == '\n' || s.back() == ' ' || s.back() == '\t')) {
      s.pop_back();
    }
    size_t i = 0;
    while (i < s.size() && (s[i] == ' ' || s[i] == '\t')) ++i;
    if (i > 0) s.erase(0, i);
    return s;
  };
  for (const auto& p : candidates) {
    std::ifstream f(p);
    if (!f.is_open()) continue;
    std::string line;
    while (std::getline(f, line)) {
      size_t eq = line.find('=');
      if (eq == std::string::npos || eq == 0) continue;
      std::string k = trim(line.substr(0, eq));
      std::string v = trim(line.substr(eq + 1));
      if (k == "target_fps" && !v.empty()) {
        cfg.target_fps = v;
      } else if (k == "res_scale" && (v == "1" || v == "2" || v == "3")) {
        cfg.res_scale = v;
      } else if (k == "gpu_backend" && (v == "d3d12" || v == "vulkan")) {
        cfg.gpu_backend = v;
      } else if (k == "fxaa_mode" && (v == "none" || v == "fxaa" || v == "fxaa_extreme")) {
        cfg.fxaa_mode = v;
      } else if (k == "shadow_quality" &&
                 (v == "ultra" || v == "high" || v == "medium" || v == "low")) {
        cfg.shadow_quality = v;
      } else if (k == "keep_msaa" && !v.empty()) {
        cfg.has_keep_msaa = true;
        cfg.keep_msaa = (v == "true" || v == "1");
      }
    }
    break;
  }
  return cfg;
}

int DetectDesktopRefreshRateHz() {
#ifdef _WIN32
  DEVMODEW dm{};
  dm.dmSize = sizeof(dm);
  if (EnumDisplaySettingsW(nullptr, ENUM_CURRENT_SETTINGS, &dm) && dm.dmDisplayFrequency >= 24 &&
      dm.dmDisplayFrequency <= 480) {
    return static_cast<int>(dm.dmDisplayFrequency);
  }
#endif
  return 60;
}

int ParseShadowQualityLevel(std::string_view q) {
  if (q == "ultra") return 0;
  if (q == "medium") return 2;
  if (q == "low") return 3;
  return 1;  // high (default)
}

const char* ShadowQualityName(int level) {
  switch (level) {
    case 0: return "ultra";
    case 2: return "medium";
    case 3: return "low";
    default: return "high";
  }
}

#ifdef _WIN32
constexpr UINT kAppIconResourceId = 101;

void ApplyWin32WindowIcon(rex::ui::IUISystem* ui) {
  if (!ui || !ui->HasWindow()) return;
  auto native = ui->GetNativeWindow();
  if (!native || native->type != rex::NativeWindow::Type::kWin32 || !native->window) {
    return;
  }
  HWND hwnd = static_cast<HWND>(native->window);
  HINSTANCE hinst = GetModuleHandleW(nullptr);
  HICON hicon_big = static_cast<HICON>(LoadImageW(
      hinst, MAKEINTRESOURCEW(kAppIconResourceId), IMAGE_ICON,
      GetSystemMetrics(SM_CXICON), GetSystemMetrics(SM_CYICON), LR_SHARED));
  HICON hicon_small = static_cast<HICON>(LoadImageW(
      hinst, MAKEINTRESOURCEW(kAppIconResourceId), IMAGE_ICON,
      GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON), LR_SHARED));
  if (hicon_big) {
    SendMessageW(hwnd, WM_SETICON, ICON_BIG, reinterpret_cast<LPARAM>(hicon_big));
    SetClassLongPtrW(hwnd, GCLP_HICON, reinterpret_cast<LONG_PTR>(hicon_big));
  }
  if (hicon_small) {
    SendMessageW(hwnd, WM_SETICON, ICON_SMALL, reinterpret_cast<LPARAM>(hicon_small));
    SetClassLongPtrW(hwnd, GCLP_HICONSM, reinterpret_cast<LONG_PTR>(hicon_small));
  }
}
#endif

}  // namespace

class JoyRideTurboApp : public rex::app::TitleApp {
 public:
  JoyRideTurboApp() : TitleApp("joy_ride_turbo", kPPCImageConfig) {}

 protected:
  rex::Result<void> OnConfigure(rex::SettingsRegistry& settings) override {
    auto set = [&](std::string_view key, std::string_view value) {
      (void)settings.SetText(rex::SettingLayer::kTitle, key, value);
    };

    // Auto-locate extracted assets so joy_ride_turbo.exe can be launched directly.
    if (auto game_root = FindDefaultGameRoot(); !game_root.empty()) {
      set("title.game_root", game_root.string());
    }

    // Unlock full XBLA title (non-trial), expand memory budget, allow .rdata timestep patch.
    set("kernel.license_mask", "1");
    set("runtime.title_memory_mb", "0");
    set("runtime.writable_code_segments", "true");
    set("apu.max_queued_frames", "12");

    // Window & graphics defaults: 1440p (2x), 16x AF, 120 FPS target.
    // Apply any user-saved graphics settings from jrt_controls.ini as title defaults
    // (explicit CLI flags passed at launch still take precedence).
    const SavedGraphicsConfig saved_gfx = LoadSavedGraphicsConfig();
    const std::string eff_fps = saved_gfx.target_fps.empty() ? "120.0" : saved_gfx.target_fps;
    const std::string eff_scale = saved_gfx.res_scale.empty() ? "2" : saved_gfx.res_scale;
    const char* shadow_env = std::getenv("JRT_SHADOW_QUALITY");
    const std::string eff_shadow = (shadow_env && *shadow_env)
                                       ? std::string(shadow_env)
                                       : (saved_gfx.shadow_quality.empty() ? "high"
                                                                           : saved_gfx.shadow_quality);
    g_jrt_shadow_quality.store(ParseShadowQualityLevel(eff_shadow), std::memory_order_relaxed);
    const int monitor_hz = DetectDesktopRefreshRateHz();
    const int desired_fps_hz = static_cast<int>(std::strtod(eff_fps.c_str(), nullptr) + 0.5);
    const int video_refresh_hz =
        std::clamp(std::max(monitor_hz, desired_fps_hz > 0 ? desired_fps_hz : monitor_hz), 60, 240);
    set("ui.title", "Joy Ride Turbo");
    set("ui.video_mode_refresh_rate", std::to_string(video_refresh_hz));
    set("gpu.vsync", "false");
    set("gpu.frame_limit", eff_fps);
    set("gpu.resolution_scale_x", eff_scale);
    set("gpu.resolution_scale_y", eff_scale);
    if (!saved_gfx.gpu_backend.empty()) {
      set("gpu.driver", saved_gfx.gpu_backend);
    }
    if (!saved_gfx.fxaa_mode.empty()) {
      set("gpu.xenos.swap_post_effect", saved_gfx.fxaa_mode);
    }
    if (saved_gfx.has_keep_msaa && std::getenv("JRT_KEEP_MSAA") == nullptr) {
#ifdef _WIN32
      _putenv_s("JRT_KEEP_MSAA", saved_gfx.keep_msaa ? "1" : "0");
#endif
    }
    set("gpu.anisotropic_override", "5");
    set("gpu.d3d12.readback_resolve", "false");
    set("gpu.xenos.readback_memexport", "false");
    set("gpu.d3d12.submit_on_primary_buffer_end", "false");
    // Rely on hardware OS page-write watches (WatchPhysicalWrites) instead of wiping
    // all static vertex/index buffer valid flags every frame.
    set("gpu.xenos.clear_memory_page_state", "false");
    // Evaluate unclipped D3D9 clear-quad VS bounds on CPU so 1280x720 depth/stencil clears
    // do not claim all 2048 EDRAM tiles and thrash ownership with the color buffer.
    set("gpu.xenos.execute_unclipped_draw_vs_on_cpu", "true");

    // Native PC racing keyboard bindings matched to Joy Ride Turbo's data/input/gamepad.lua
    // (controllers still work simultaneously). Explicitly override all rexhid defaults so
    // Shift+Arrows (DPad) and Arrows (Right Stick) never collide with driving controls.
    set("hid.mnk_mode", "true");
    set("hid.keybind_right_trigger", "W,Up");            // Accelerate (RT)
    set("hid.keybind_left_trigger", "S,Down");           // Brake / Reverse (LT)
    set("hid.keybind_lstick_left", "A,Left");            // Steer Left / Air Spin
    set("hid.keybind_lstick_right", "D,Right");          // Steer Right / Air Spin
    set("hid.keybind_lstick_up", "W,Up");                // Air Flip Up / Menu Up
    set("hid.keybind_lstick_down", "S,Down");            // Air Flip Down / Menu Down
    set("hid.keybind_x", "LShift");                      // Drift (X)
    set("hid.keybind_b", "Space,Backspace");             // Boost / Menu Back (B)
    set("hid.keybind_a", "Return,E");                    // Use Item / Select (A)
    set("hid.keybind_y", "C");                           // Look Behind (Y)
    set("hid.keybind_left_shoulder", "Q");               // Look Behind / Prev Tab (LB)
    set("hid.keybind_right_shoulder", "V");              // Change Camera / Next Tab (RB)
    set("hid.keybind_back", "R");                        // Reset Car (Back)
    set("hid.keybind_start", "Escape");                  // Pause (Start)
    set("hid.keybind_rstick_up", "I");                   // Air Flip / Wheelie (RS Up)
    set("hid.keybind_rstick_down", "K");                 // Air Flip (RS Down)
    set("hid.keybind_rstick_left", "J");                 // Air Roll Left / Cam Left (RS Left)
    set("hid.keybind_rstick_right", "L");                // Air Roll Right / Cam Right (RS Right)
    set("hid.keybind_rstick_press", "H");                // Horn (RS Click)
    set("hid.keybind_lstick_press", "");                 // Unbound (avoid colliding with A/F)
    set("hid.keybind_dpad_up", "Numpad8");               // D-Pad Up (avoid Shift+Up)
    set("hid.keybind_dpad_down", "Numpad2");             // D-Pad Down (avoid Shift+Down)
    set("hid.keybind_dpad_left", "Numpad4");             // D-Pad Left (avoid Shift+Left)
    set("hid.keybind_dpad_right", "Numpad6");            // D-Pad Right (avoid Shift+Right)

    return rex::app::TitleApp::OnConfigure(settings);
  }

  rex::Result<void> OnInit() override {
    auto res = rex::app::TitleApp::OnInit();
    if (!res) return res;
    if (auto* ui = FindUI()) {
#ifdef _WIN32
      ApplyWin32WindowIcon(ui);
      ui->PostTask([ui] { ApplyWin32WindowIcon(ui); });
#endif
      // Suppress the SDK's default bottom-right ImGui toast so only our Xbox 360 toast renders.
      auto& style = ui->GetStyle();
      style.metrics.toast_padding = -20000.0f;
      style.metrics.window_alpha.toast = 0.0f;
      style.toast.text.a = 0.0f;
      style.toast.title.a = 0.0f;

      ui->AddDialog(std::make_unique<SonaCreditBadge>());
      xbox_toast_ = std::make_unique<Xbox360AchievementToast>(*ui);
      xbox_toast_dialog_guard_ = ui->AddDialog(*xbox_toast_);
    }
    return res;
  }

  rex::Result<void> OnTitleLaunch(rex::kernel::TitleRuntime& title) override {
#ifdef _WIN32
    if (auto* ui = FindUI()) {
      ui->PostTask([ui] { ApplyWin32WindowIcon(ui); });
    }
#endif
    if (xbox_toast_) {
      g_jrt_audio_system.store(&GetAudio(), std::memory_order_relaxed);
      auto& ach_mgr = title.GetAchievementManager();
      xbox_toast_->SetPreviewCatalog(ach_mgr.ListAchievements());
      achievement_callback_guard_ = ach_mgr.RegisterNotificationCallback(
          [toast = xbox_toast_.get()](const rex::xam::AchievementEvent& event) {
            if (toast) {
              toast->Push(event.achievement);
            }
          });
    }
    const auto& gs = GetGraphics().GetSettings();
    const double target_fps = gs.frame_limit.Get();
    const int scale_x = gs.resolution_scale_x.Get();
    const int scale_y = gs.resolution_scale_y.Get();
    g_jrt_res_scale.store(std::max(scale_x, scale_y), std::memory_order_relaxed);
    const char* native_scale_env = std::getenv("JRT_NATIVE_OFFSCREEN_SCALE");
    g_jrt_native_offscreen_scale.store(
        native_scale_env != nullptr && std::strcmp(native_scale_env, "1") == 0,
        std::memory_order_relaxed);
    const int eff_w = 1280 * scale_x;
    const int eff_h = 720 * scale_y;
    const char* msaa_env = std::getenv("JRT_KEEP_MSAA");
    const bool keep_msaa = msaa_env && std::strcmp(msaa_env, "1") == 0;
    REXLOG_INFO(
        "[JRT Config] driver={} | resolution={}x{} ({}x{}) | target_fps={} | monitor_hz={} | "
        "vsync={} | msaa={} | shadows={} | aniso_override={} | player_name={}",
        GetGraphics().GetDriverName(), eff_w, eff_h, scale_x, scale_y,
        (target_fps > 0.0) ? std::to_string(static_cast<int>(target_fps + 0.5)) : "uncapped",
        DetectDesktopRefreshRateHz(), gs.vsync.Get() ? "on" : "off", keep_msaa ? "4x" : "1x",
        ShadowQualityName(g_jrt_shadow_quality.load(std::memory_order_relaxed)),
        gs.anisotropic_override.Get(), GetJrtPlayerNameForLog());

    // Scale the game's fixed 1/30s timestep constants to match target FPS
    // so 120 FPS (or any target FPS: 30, 60, 120, 144, 165, 240) runs at true 1.0x real-time speed.
    auto* base = title.GetMembase().GetBase();
    if (base != nullptr) {
      g_jrt_target_fps.store(target_fps, std::memory_order_relaxed);
      double sim_fps = (target_fps > 0.0) ? target_fps : 120.0;
      float new_dt = static_cast<float>(1.0 / sim_fps);
      rex::u32 bits_be = __builtin_bswap32(std::bit_cast<rex::u32>(new_dt));
      for (rex::u32 addr : kGuestTimestepAddrs) {
        rex::u32 orig_be = 0;
        std::memcpy(&orig_be, base + addr, sizeof(orig_be));
        if (__builtin_bswap32(orig_be) == kOriginalDt30Bits) {
          std::memcpy(base + addr, &bits_be, sizeof(bits_be));
        }
      }
    }
    return rex::app::TitleApp::OnTitleLaunch(title);
  }

  void OnRelease() override {
    g_jrt_audio_system.store(nullptr, std::memory_order_relaxed);
    achievement_callback_guard_ = {};
    xbox_toast_dialog_guard_ = {};
    xbox_toast_.reset();
    rex::app::TitleApp::OnRelease();
  }

 private:
  std::unique_ptr<Xbox360AchievementToast> xbox_toast_;
  rex::ScopeGuard xbox_toast_dialog_guard_;
  rex::ScopeGuard achievement_callback_guard_;
};

REX_TITLE_APP(JoyRideTurboApp)
