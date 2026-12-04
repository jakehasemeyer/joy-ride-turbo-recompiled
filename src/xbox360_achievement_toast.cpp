// Xbox 360 NXE/Metro-style Achievement Unlocked toast overlay for Joy Ride Turbo.
// Automatically loads optional user-extracted Xbox 360 NAND assets (NotifyPopup.wav,
// dashicon.png, Achievement.png) when present on disk, with a clean-room fallback.

#include "xbox360_achievement_toast.h"

#include <algorithm>
#include <cmath>
#include <cstdlib>
#include <cstring>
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
#include <wincodec.h>
#endif

#include <imgui_internal.h>
#include <rex/logging/log_category.h>

namespace {

constexpr float kPi = 3.14159265358979323846f;

// Animation timeline (seconds) modeled after the Xbox 360 NXE/Metro achievement toast.
constexpr float kPopInEnd = 0.16f;
constexpr float kExpandEnd = 0.44f;
constexpr float kFlipToTrophyStart = 1.10f;
constexpr float kFlipToTrophyEnd = 1.38f;
constexpr float kFlipToOrbStart = 3.35f;
constexpr float kFlipToOrbEnd = 3.63f;
constexpr float kCollapseStart = 3.63f;
constexpr float kCollapseEnd = 3.96f;
constexpr float kPopOutEnd = 4.18f;
constexpr float kTotalDisplaySeconds = 4.35f;

float Clamp01(float v) {
  return std::clamp(v, 0.0f, 1.0f);
}

float EaseOutCubic(float t) {
  t = Clamp01(t);
  float inv = 1.0f - t;
  return 1.0f - inv * inv * inv;
}

float EaseInOutCubic(float t) {
  t = Clamp01(t);
  return t < 0.5f ? 4.0f * t * t * t : 1.0f - std::pow(-2.0f * t + 2.0f, 3.0f) * 0.5f;
}

float EaseOutBack(float t) {
  t = Clamp01(t);
  constexpr float c1 = 1.50f;
  constexpr float c3 = c1 + 1.0f;
  float x = t - 1.0f;
  return 1.0f + c3 * x * x * x + c1 * x * x;
}

ImU32 RGBA(int r, int g, int b, float a) {
  int ai = std::clamp(static_cast<int>(a * 255.0f + 0.5f), 0, 255);
  return IM_COL32(r, g, b, ai);
}

std::filesystem::path FindAssetInParents(const std::vector<std::filesystem::path>& roots,
                                         const std::vector<std::filesystem::path>& rel_candidates) {
  namespace fs = std::filesystem;
  std::error_code ec;
  for (const auto& root : roots) {
    fs::path dir = root;
    for (int depth = 0; depth <= 6 && !dir.empty(); ++depth) {
      for (const auto& rel : rel_candidates) {
        fs::path candidate = dir / rel;
        if (fs::is_regular_file(candidate, ec)) {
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

#ifdef _WIN32
bool DecodePngFileToRGBA(const std::filesystem::path& path, std::vector<unsigned char>& out_rgba,
                         int& out_w, int& out_h) {
  out_rgba.clear();
  out_w = 0;
  out_h = 0;

  HRESULT hr_init = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
  const bool need_uninit = SUCCEEDED(hr_init);

  IWICImagingFactory* factory = nullptr;
  IWICBitmapDecoder* decoder = nullptr;
  IWICBitmapFrameDecode* frame = nullptr;
  IWICFormatConverter* converter = nullptr;
  bool ok = false;

  do {
    if (FAILED(CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER,
                                IID_PPV_ARGS(&factory)))) {
      break;
    }
    if (FAILED(factory->CreateDecoderFromFilename(path.c_str(), nullptr, GENERIC_READ,
                                                  WICDecodeMetadataCacheOnLoad, &decoder))) {
      break;
    }
    if (FAILED(decoder->GetFrame(0, &frame))) {
      break;
    }
    UINT w = 0, h = 0;
    if (FAILED(frame->GetSize(&w, &h)) || w == 0 || h == 0 || w > 1024 || h > 1024) {
      break;
    }
    if (FAILED(factory->CreateFormatConverter(&converter))) {
      break;
    }
    if (FAILED(converter->Initialize(frame, GUID_WICPixelFormat32bppRGBA, WICBitmapDitherTypeNone,
                                     nullptr, 0.0, WICBitmapPaletteTypeCustom))) {
      break;
    }
    const UINT stride = w * 4;
    out_rgba.resize(static_cast<size_t>(stride) * h);
    if (FAILED(converter->CopyPixels(nullptr, stride, static_cast<UINT>(out_rgba.size()),
                                     out_rgba.data()))) {
      out_rgba.clear();
      break;
    }
    out_w = static_cast<int>(w);
    out_h = static_cast<int>(h);
    ok = true;
  } while (false);

  if (converter) converter->Release();
  if (frame) frame->Release();
  if (decoder) decoder->Release();
  if (factory) factory->Release();
  if (need_uninit) CoUninitialize();
  return ok;
}
#endif

}  // namespace

Xbox360AchievementToast::Xbox360AchievementToast(rex::ui::IUISystem& ui)
    : ui_(ui), created_at_(std::chrono::steady_clock::now()) {
  DiscoverExtractedAssets();
  LoadFonts();
  if (const char* delay_env = std::getenv("JRT_PREVIEW_TOAST_DELAY_SEC");
      delay_env && *delay_env) {
    float sec = std::strtof(delay_env, nullptr);
    if (sec >= 0.0f) {
      auto_preview_delay_sec_ = sec;
    }
  }
}

Xbox360AchievementToast::~Xbox360AchievementToast() {
  if (ImGui::GetCurrentContext()) {
    if (orb_texture_) {
      ImGui::UnregisterUserTexture(orb_texture_.get());
    }
    if (trophy_texture_) {
      ImGui::UnregisterUserTexture(trophy_texture_.get());
    }
  }
  orb_texture_.reset();
  trophy_texture_.reset();
}

void Xbox360AchievementToast::DiscoverExtractedAssets() {
  namespace fs = std::filesystem;
  std::vector<fs::path> roots;

  if (const char* env_dir = std::getenv("JRT_XBOX360_ASSETS_DIR"); env_dir && *env_dir) {
    roots.emplace_back(env_dir);
  }
#ifdef _WIN32
  wchar_t exe_buf[MAX_PATH] = {};
  DWORD len = GetModuleFileNameW(nullptr, exe_buf, MAX_PATH);
  if (len > 0 && len < MAX_PATH) {
    roots.push_back(fs::path(exe_buf).parent_path());
  }
#endif
  std::error_code ec;
  if (auto cwd = fs::current_path(ec); !ec && !cwd.empty()) {
    roots.push_back(cwd);
  }

  sound_wav_path_ = FindAssetInParents(
      roots, {
                 fs::path("NotifyPopup.wav"),
                 fs::path("sounds_wav") / "NotifyPopup.wav",
                 fs::path("xbox360_ui") / "NotifyPopup.wav",
                 fs::path("nand_assets") / "NotifyPopup.wav",
                 fs::path("extracted_nand") / "assets" / "sounds_wav" / "NotifyPopup.wav",
             });

  orb_png_path_ = FindAssetInParents(
      roots, {
                 fs::path("dashicon.png"),
                 fs::path("xbox360_ui") / "dashicon.png",
                 fs::path("nand_assets") / "dashicon.png",
                 fs::path("extracted_nand") / "assets" / "xam" / "xam" / "dashicon.png",
             });

  trophy_png_path_ = FindAssetInParents(
      roots, {
                 fs::path("Achievement.png"),
                 fs::path("xbox360_ui") / "Achievement.png",
                 fs::path("nand_assets") / "Achievement.png",
                 fs::path("extracted_nand") / "assets" / "xam" / "xam" / "Achievement.png",
             });

  REXLOG_INFO("[JRT Achievements] Xbox 360 toast ready | sound={} | orb={} | trophy={}",
              sound_wav_path_.empty() ? "<none>" : sound_wav_path_.string(),
              orb_png_path_.empty() ? "<procedural>" : orb_png_path_.string(),
              trophy_png_path_.empty() ? "<procedural>" : trophy_png_path_.string());
}

void Xbox360AchievementToast::LoadFonts() {
#ifdef _WIN32
  // Use Segoe UI Regular/Semibold (same clean sans-serif family as Xbox 360 NXE/Metro).
  namespace fs = std::filesystem;
  std::error_code ec;
  ImFontAtlas& atlas = ui_.GetFonts();
  const fs::path win_fonts = "C:/Windows/Fonts";
  const fs::path regular_path = win_fonts / "segoeui.ttf";
  const fs::path semibold_path = win_fonts / "seguisb.ttf";

  if (fs::is_regular_file(semibold_path, ec)) {
    ImFontConfig cfg;
    cfg.OversampleH = 2;
    cfg.OversampleV = 2;
    font_regular_ = atlas.AddFontFromFileTTF(semibold_path.string().c_str(), 20.0f, &cfg);
  } else if (fs::is_regular_file(regular_path, ec)) {
    ImFontConfig cfg;
    cfg.OversampleH = 2;
    cfg.OversampleV = 2;
    font_regular_ = atlas.AddFontFromFileTTF(regular_path.string().c_str(), 20.0f, &cfg);
  }
#endif
}

std::unique_ptr<ImTextureData> Xbox360AchievementToast::LoadPngTexture(
    const std::filesystem::path& path, const char* label) {
#ifdef _WIN32
  if (path.empty() || !ImGui::GetCurrentContext()) {
    return nullptr;
  }
  std::vector<unsigned char> rgba;
  int w = 0, h = 0;
  if (!DecodePngFileToRGBA(path, rgba, w, h)) {
    REXLOG_WARN("[JRT Achievements] Failed to decode {} ({})", label, path.string());
    return nullptr;
  }
  auto tex = std::make_unique<ImTextureData>();
  tex->Create(ImTextureFormat_RGBA32, w, h);
  std::memcpy(tex->GetPixels(), rgba.data(), rgba.size());
  tex->UseColors = true;
  ImGui::RegisterUserTexture(tex.get());
  REXLOG_INFO("[JRT Achievements] Loaded {} texture {}x{}", label, w, h);
  return tex;
#else
  (void)path;
  (void)label;
  return nullptr;
#endif
}

void Xbox360AchievementToast::LoadExtractedTextures() {
  orb_texture_ = LoadPngTexture(orb_png_path_, "Xbox orb");
  trophy_texture_ = LoadPngTexture(trophy_png_path_, "trophy icon");
}

void Xbox360AchievementToast::EnsureResourcesLoaded() {
  if (resources_initialized_) {
    return;
  }
  resources_initialized_ = true;
  LoadExtractedTextures();
}

void Xbox360AchievementToast::PlayUnlockSound() const {
#ifdef _WIN32
  if (sound_wav_path_.empty()) {
    return;
  }
  PlaySoundW(sound_wav_path_.c_str(), nullptr, SND_FILENAME | SND_ASYNC | SND_NODEFAULT);
#endif
}

void Xbox360AchievementToast::Push(const rex::Achievement& achievement) {
  std::lock_guard<std::mutex> lock(mutex_);
  queue_.push_back({achievement, std::nullopt, false});
}

void Xbox360AchievementToast::SetPreviewCatalog(std::vector<rex::Achievement> achievements) {
  std::lock_guard<std::mutex> lock(mutex_);
  preview_catalog_ = std::move(achievements);
  preview_index_ = 0;
}

void Xbox360AchievementToast::TriggerPreview() {
  rex::Achievement sample;
  {
    std::lock_guard<std::mutex> lock(mutex_);
    if (!preview_catalog_.empty()) {
      sample = preview_catalog_[preview_index_ % preview_catalog_.size()];
      ++preview_index_;
    } else {
      sample.id = 147;
      sample.label = "Sports Star";
      sample.gamerscore = 10;
    }
    queue_.push_back({std::move(sample), std::nullopt, false});
  }
}

bool Xbox360AchievementToast::NeedsContinuousPaint() const {
  std::lock_guard<std::mutex> lock(mutex_);
  return !queue_.empty();
}

void Xbox360AchievementToast::DrawOrbBadge(ImDrawList* dl, ImVec2 center, float radius,
                                           float scale_x, float alpha) const {
  if (scale_x < 0.02f || alpha <= 0.005f) return;

  if (orb_texture_ && orb_texture_->Status == ImTextureStatus_OK &&
      orb_texture_->GetTexID() != ImTextureID_Invalid) {
    const float hw = radius * scale_x;
    const float hh = radius;
    const ImTextureRef tex_ref = orb_texture_->GetTexRef();
    dl->AddImage(tex_ref, ImVec2(center.x - hw, center.y - hh),
                 ImVec2(center.x + hw, center.y + hh), ImVec2(0.0f, 0.0f), ImVec2(1.0f, 1.0f),
                 RGBA(255, 255, 255, alpha));
    return;
  }

  // Clean-room fallback: authentic silver/pearl-white sphere with vibrant Xbox-green X.
  const int segs = 40;
  auto add_ellipse = [&](float erx, float ery, ImU32 col, ImVec2 offset = ImVec2(0, 0)) {
    dl->PathClear();
    for (int i = 0; i < segs; ++i) {
      float a = (2.0f * kPi * static_cast<float>(i)) / static_cast<float>(segs);
      dl->PathLineTo(ImVec2(center.x + offset.x * scale_x + std::cos(a) * erx,
                            center.y + offset.y + std::sin(a) * ery));
    }
    dl->PathFillConvex(col);
  };

  const float rx = radius * scale_x;
  const float ry = radius;

  // Pearl-silver metallic sphere
  add_ellipse(rx, ry, RGBA(132, 136, 138, alpha));
  add_ellipse(rx * 0.90f, ry * 0.90f, RGBA(184, 188, 190, alpha),
              ImVec2(-radius * 0.04f, -radius * 0.04f));
  add_ellipse(rx * 0.72f, ry * 0.72f, RGBA(232, 236, 236, alpha),
              ImVec2(-radius * 0.08f, -radius * 0.10f));

  // Vibrant Xbox-green curved X across the silver orb
  const float thick = std::max(1.6f, radius * 0.23f);
  auto draw_x_arc = [&](float sign_x, ImU32 col, float width_px) {
    ImVec2 p0(center.x + sign_x * (-0.54f * rx), center.y - 0.56f * ry);
    ImVec2 p1(center.x + sign_x * (0.04f * rx), center.y - 0.16f * ry);
    ImVec2 p2(center.x + sign_x * (0.28f * rx), center.y + 0.16f * ry);
    ImVec2 p3(center.x + sign_x * (0.58f * rx), center.y + 0.56f * ry);
    dl->AddBezierCubic(p0, p1, p2, p3, col, width_px, 16);
  };
  draw_x_arc(+1.0f, RGBA(44, 138, 10, alpha * 0.95f), thick * 1.15f);
  draw_x_arc(-1.0f, RGBA(44, 138, 10, alpha * 0.95f), thick * 1.15f);
  draw_x_arc(+1.0f, RGBA(132, 224, 28, alpha * 0.92f), thick * 0.60f);
  draw_x_arc(-1.0f, RGBA(132, 224, 28, alpha * 0.92f), thick * 0.60f);

  // Subtle top highlight
  add_ellipse(rx * 0.42f, ry * 0.22f, RGBA(255, 255, 255, alpha * 0.30f),
              ImVec2(0.0f, -radius * 0.48f));
}

void Xbox360AchievementToast::DrawTrophyBadge(ImDrawList* dl, ImVec2 center, float radius,
                                              float scale_x, float alpha) const {
  if (scale_x < 0.02f || alpha <= 0.005f) return;

  const int segs = 40;
  const float rx = radius * scale_x;
  const float ry = radius;

  auto add_ellipse = [&](float erx, float ery, ImU32 col, ImVec2 offset = ImVec2(0, 0)) {
    dl->PathClear();
    for (int i = 0; i < segs; ++i) {
      float a = (2.0f * kPi * static_cast<float>(i)) / static_cast<float>(segs);
      dl->PathLineTo(ImVec2(center.x + offset.x * scale_x + std::cos(a) * erx,
                            center.y + offset.y + std::sin(a) * ery));
    }
    dl->PathFillConvex(col);
  };

  // Authentic Xbox 360 dark-charcoal inner disc behind the crisp white trophy icon
  add_ellipse(rx, ry, RGBA(42, 45, 48, alpha));
  add_ellipse(rx * 0.88f, ry * 0.88f, RGBA(56, 60, 64, alpha),
              ImVec2(0.0f, -radius * 0.06f));

  if (trophy_texture_ && trophy_texture_->Status == ImTextureStatus_OK &&
      trophy_texture_->GetTexID() != ImTextureID_Invalid) {
    const float icon_half_w = radius * 0.72f * scale_x;
    const float icon_half_h = radius * 0.72f;
    const ImTextureRef tex_ref = trophy_texture_->GetTexRef();
    dl->AddImage(tex_ref, ImVec2(center.x - icon_half_w, center.y - icon_half_h),
                 ImVec2(center.x + icon_half_w, center.y + icon_half_h), ImVec2(0.0f, 0.0f),
                 ImVec2(1.0f, 1.0f), RGBA(242, 245, 248, alpha));
  } else {
    // Clean-room vector trophy silhouette fallback
    const ImU32 white = RGBA(242, 245, 248, alpha);
    const float s = radius * 0.64f;
    auto pt = [&](float nx, float ny) {
      return ImVec2(center.x + nx * s * scale_x, center.y + ny * s);
    };
    dl->AddRectFilled(pt(-0.46f, -0.68f), pt(0.46f, 0.02f), white, s * 0.20f);
    dl->AddRectFilled(pt(-0.56f, -0.76f), pt(0.56f, -0.58f), white, s * 0.08f);
    const float hw = std::max(1.5f, s * 0.14f);
    dl->AddBezierCubic(pt(-0.44f, -0.56f), pt(-0.88f, -0.52f), pt(-0.84f, -0.02f),
                       pt(-0.36f, -0.06f), white, hw, 10);
    dl->AddBezierCubic(pt(0.44f, -0.56f), pt(0.88f, -0.52f), pt(0.84f, -0.02f),
                       pt(0.36f, -0.06f), white, hw, 10);
    dl->AddRectFilled(pt(-0.14f, 0.00f), pt(0.14f, 0.44f), white);
    dl->AddRectFilled(pt(-0.44f, 0.42f), pt(0.44f, 0.64f), white, s * 0.08f);
  }
}

bool Xbox360AchievementToast::Draw(ImGuiIO& io) {
  EnsureResourcesLoaded();

#ifdef _WIN32
  // F8 preview hotkey (only when our game window has focus, edge-triggered).
  if (ui_.IsFocused()) {
    const bool f8_down = (GetAsyncKeyState(VK_F8) & 0x8000) != 0;
    if (f8_down && !f8_was_down_) {
      TriggerPreview();
    }
    f8_was_down_ = f8_down;
  } else {
    f8_was_down_ = false;
  }
#endif

  const auto now = std::chrono::steady_clock::now();

  if (auto_preview_delay_sec_ >= 0.0f && !auto_preview_fired_) {
    float elapsed = std::chrono::duration<float>(now - created_at_).count();
    if (elapsed >= auto_preview_delay_sec_) {
      auto_preview_fired_ = true;
      TriggerPreview();
    }
  }

  PendingToast current;
  float age = 0.0f;
  bool should_play_sound = false;

  {
    std::lock_guard<std::mutex> lock(mutex_);
    while (!queue_.empty()) {
      auto& front = queue_.front();
      if (!front.visible_since) {
        front.visible_since = now;
      }
      age = std::chrono::duration<float>(now - *front.visible_since).count();
      if (age >= kTotalDisplaySeconds) {
        queue_.pop_front();
      } else {
        break;
      }
    }
    if (queue_.empty()) {
      return true;
    }
    if (!queue_.front().sound_played) {
      queue_.front().sound_played = true;
      should_play_sound = true;
    }
    current = queue_.front();
  }

  if (should_play_sound) {
    PlayUnlockSound();
  }

  // Resolution-independent scaling (1.0 at 720p, 1.5 at 1080p, 2.0 at 1440p).
  const float scale = std::clamp(io.DisplaySize.y / 720.0f, 0.75f, 2.5f);
  const float pill_h = 62.0f * scale;

  ImFont* f = font_regular_ ? font_regular_ : ImGui::GetFont();
  const float font_px = 19.5f * scale;

  const char* heading = "Achievement unlocked";
  const std::string line2 =
      std::to_string(current.achievement.gamerscore) + "G - " +
      (current.achievement.label.empty() ? std::string("Achievement") : current.achievement.label);

  const ImVec2 heading_sz = f->CalcTextSizeA(font_px, FLT_MAX, 0.0f, heading);
  const ImVec2 line2_sz = f->CalcTextSizeA(font_px, FLT_MAX, 0.0f, line2.c_str());
  const float text_w = std::max(heading_sz.x, line2_sz.x);

  const float left_slot = pill_h + 8.0f * scale;
  const float right_pad = 28.0f * scale;
  const float full_w = std::clamp(left_slot + text_w + right_pad, 285.0f * scale, 600.0f * scale);

  // Animation envelope: pop-in, horizontal expand, hold, collapse, pop-out.
  float pop_scale = 1.0f;
  float expand = 0.0f;
  float alpha = 1.0f;
  float text_alpha = 0.0f;

  if (age < kPopInEnd) {
    float u = age / kPopInEnd;
    pop_scale = 0.35f + 0.65f * EaseOutBack(u);
    alpha = Clamp01(u * 2.5f);
    expand = 0.0f;
  } else if (age < kExpandEnd) {
    float u = (age - kPopInEnd) / (kExpandEnd - kPopInEnd);
    expand = EaseOutCubic(u);
    text_alpha = Clamp01((u - 0.35f) / 0.65f);
  } else if (age < kCollapseStart) {
    expand = 1.0f;
    text_alpha = 1.0f;
  } else if (age < kCollapseEnd) {
    float u = (age - kCollapseStart) / (kCollapseEnd - kCollapseStart);
    expand = 1.0f - EaseInOutCubic(u);
    text_alpha = Clamp01(1.0f - u * 2.4f);
  } else if (age < kPopOutEnd) {
    float u = (age - kCollapseEnd) / (kPopOutEnd - kCollapseEnd);
    pop_scale = 1.0f - 0.65f * EaseInOutCubic(u);
    alpha = 1.0f - u;
    expand = 0.0f;
  } else {
    return true;
  }

  // Badge 3D horizontal flip state (Xbox 360 Orb <-> Achievement Trophy)
  bool show_trophy = false;
  float flip_scale_x = 1.0f;
  if (age >= kFlipToTrophyStart && age < kFlipToTrophyEnd) {
    float u = (age - kFlipToTrophyStart) / (kFlipToTrophyEnd - kFlipToTrophyStart);
    float c = std::cos(u * kPi);
    show_trophy = (c < 0.0f);
    flip_scale_x = std::abs(c);
  } else if (age >= kFlipToTrophyEnd && age < kFlipToOrbStart) {
    show_trophy = true;
    flip_scale_x = 1.0f;
  } else if (age >= kFlipToOrbStart && age < kFlipToOrbEnd) {
    float u = (age - kFlipToOrbStart) / (kFlipToOrbEnd - kFlipToOrbStart);
    float c = std::cos(u * kPi);
    show_trophy = (c > 0.0f);
    flip_scale_x = std::abs(c);
  }

  // Geometry: bottom-center of screen, Xbox 360 title-safe vertical margin.
  const float cur_h = pill_h * pop_scale;
  const float cur_r = cur_h * 0.5f;
  const float cur_w = (pill_h + (full_w - pill_h) * expand) * pop_scale;

  const float cx = io.DisplaySize.x * 0.5f;
  const float cy = io.DisplaySize.y - std::max(60.0f * scale, io.DisplaySize.y * 0.095f);
  const ImVec2 p_min(cx - cur_w * 0.5f, cy - cur_h * 0.5f);
  const ImVec2 p_max(cx + cur_w * 0.5f, cy + cur_h * 0.5f);

  ImDrawList* dl = ImGui::GetForegroundDrawList();

  // Soft outer ambient shadow / feather (authentic matte Xbox 360 pill silhouette)
  for (int i = 4; i >= 1; --i) {
    const float pad = static_cast<float>(i) * 1.8f * scale;
    const float a_sh = alpha * (0.09f / static_cast<float>(i));
    dl->AddRectFilled(ImVec2(p_min.x - pad * 0.5f, p_min.y - pad * 0.25f),
                      ImVec2(p_max.x + pad * 0.5f, p_max.y + pad * 0.75f), RGBA(0, 0, 0, a_sh),
                      cur_r + pad * 0.5f);
  }

  // Matte dark warm-charcoal capsule body (matching Xbox 360 NXE/Metro flat matte gray)
  dl->AddRectFilled(p_min, p_max, RGBA(62, 64, 66, alpha * 0.985f), cur_r);

  // Subtle soft vertical shade (slightly darker toward bottom, no harsh split line)
  dl->PushClipRect(ImVec2(p_min.x, cy + 2.0f * scale), p_max, true);
  dl->AddRectFilled(p_min, p_max, RGBA(40, 42, 44, alpha * 0.38f), cur_r);
  dl->PopClipRect();

  // Whisper-thin soft outer edge to keep silhouette crisp on dark backgrounds
  dl->AddRect(p_min, p_max, RGBA(200, 204, 208, alpha * 0.14f), cur_r, 0,
              std::max(1.0f, 1.0f * scale));

  // Left circular Xbox 360 Ring of Light + Guide Orb / Trophy badge
  const ImVec2 badge_center(p_min.x + cur_r, cy);
  const float outer_bezel_r = cur_r * 0.89f;
  const float ring_mid_r = cur_r * 0.74f;
  const float ring_thick = cur_r * 0.20f;
  const float inner_rim_r = cur_r * 0.62f;
  const float orb_r = cur_r * 0.60f;

  // Outer dark-black ring housing
  dl->AddCircleFilled(badge_center, outer_bezel_r, RGBA(14, 15, 16, alpha * 0.97f), 44);

  // Thick 4-quadrant Xbox 360 Ring of Light with crisp black radial dividers at 12, 3, 6, 9 o'clock
  constexpr float kDividerGap = 0.11f;
  const float q_angles[4][2] = {
      {kPi + kDividerGap, 1.5f * kPi - kDividerGap},         // Q1 (Top-Left = Player 1, lit green!)
      {1.5f * kPi + kDividerGap, 2.0f * kPi - kDividerGap},  // Q2 (Top-Right)
      {0.0f + kDividerGap, 0.5f * kPi - kDividerGap},        // Q3 (Bottom-Right)
      {0.5f * kPi + kDividerGap, kPi - kDividerGap},         // Q4 (Bottom-Left)
  };
  for (int q = 0; q < 4; ++q) {
    if (q == 0) {
      // Soft lime-green bloom around Player 1 quadrant
      dl->PathClear();
      dl->PathArcTo(badge_center, ring_mid_r, q_angles[q][0] - 0.03f, q_angles[q][1] + 0.03f, 16);
      dl->PathStroke(RGBA(126, 240, 22, alpha * 0.28f), 0, ring_thick * 1.95f);

      // Main bright Xbox lime-green P1 segment
      dl->PathClear();
      dl->PathArcTo(badge_center, ring_mid_r, q_angles[q][0], q_angles[q][1], 16);
      dl->PathStroke(RGBA(124, 226, 20, alpha * 0.98f), 0, ring_thick);

      // Inner bright yellow-green hot core
      dl->PathClear();
      dl->PathArcTo(badge_center, ring_mid_r, q_angles[q][0] + 0.05f, q_angles[q][1] - 0.05f, 14);
      dl->PathStroke(RGBA(198, 255, 86, alpha * 0.85f), 0, ring_thick * 0.48f);
    } else {
      // Inactive metallic silver-gray ring segments
      dl->PathClear();
      dl->PathArcTo(badge_center, ring_mid_r, q_angles[q][0], q_angles[q][1], 16);
      dl->PathStroke(RGBA(126, 130, 134, alpha * 0.90f), 0, ring_thick);

      // Subtle lighter inner bevel on inactive segments
      dl->PathClear();
      dl->PathArcTo(badge_center, ring_mid_r, q_angles[q][0] + 0.04f, q_angles[q][1] - 0.04f, 14);
      dl->PathStroke(RGBA(158, 162, 166, alpha * 0.55f), 0, ring_thick * 0.42f);
    }
  }

  // Dark inner recess circle framing the center orb/trophy
  dl->AddCircleFilled(badge_center, inner_rim_r, RGBA(18, 20, 22, alpha * 0.98f), 40);

  // Center badge: Official silver/green Xbox 360 Orb <-> White Achievement Trophy
  if (show_trophy) {
    DrawTrophyBadge(dl, badge_center, orb_r, flip_scale_x, alpha);
  } else {
    DrawOrbBadge(dl, badge_center, orb_r, flip_scale_x, alpha);
  }

  // Clean two-line Xbox 360 text clipped neatly inside the expanding pill
  if (text_alpha > 0.01f && expand > 0.25f) {
    const float ta = alpha * text_alpha;
    const float text_left = p_min.x + pill_h * pop_scale + 7.0f * scale;
    const float text_right = p_max.x - 16.0f * scale;

    if (text_right > text_left + 8.0f) {
      dl->PushClipRect(ImVec2(text_left - 2.0f, p_min.y), ImVec2(text_right, p_max.y), true);

      const float line_gap = 2.0f * scale;
      const float total_text_h = heading_sz.y + line2_sz.y + line_gap;
      const float y_line1 = cy - total_text_h * 0.5f - 1.0f * scale;
      const float y_line2 = y_line1 + heading_sz.y + line_gap;

      // Line 1: "Achievement unlocked" (clean soft off-white, minimal subtle shadow)
      dl->AddText(f, font_px, ImVec2(text_left + 0.8f, y_line1 + 0.8f),
                  RGBA(0, 0, 0, ta * 0.30f), heading);
      dl->AddText(f, font_px, ImVec2(text_left, y_line1),
                  RGBA(238, 240, 242, ta), heading);

      // Line 2: "<gamerscore>G - <Achievement Name>"
      dl->AddText(f, font_px, ImVec2(text_left + 0.8f, y_line2 + 0.8f),
                  RGBA(0, 0, 0, ta * 0.30f), line2.c_str());
      dl->AddText(f, font_px, ImVec2(text_left, y_line2),
                  RGBA(228, 231, 234, ta), line2.c_str());

      dl->PopClipRect();
    }
  }

  return true;
}
