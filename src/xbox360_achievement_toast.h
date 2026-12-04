// Xbox 360 NXE/Metro-style Achievement Unlocked toast overlay for Joy Ride Turbo.
// Automatically loads optional user-extracted Xbox 360 NAND assets (NotifyPopup.wav,
// Achievement.png) when present on disk, with a clean-room procedural fallback.

#pragma once

#include <chrono>
#include <deque>
#include <filesystem>
#include <memory>
#include <mutex>
#include <optional>
#include <string>
#include <vector>

#include <imgui.h>
#include <rex/title.h>
#include <rex/ui/ui_system.h>

class Xbox360AchievementToast final : public rex::ui::DialogBase {
 public:
  explicit Xbox360AchievementToast(rex::ui::IUISystem& ui);
  ~Xbox360AchievementToast() override;

  // Queues an achievement unlock notification. Thread-safe.
  void Push(const rex::Achievement& achievement);

  // Supplies the title's achievement catalog so F8 can preview real achievements
  // without altering persisted unlock progress. Thread-safe.
  void SetPreviewCatalog(std::vector<rex::Achievement> achievements);

  // Triggers a single preview toast immediately. Thread-safe.
  void TriggerPreview();

  bool NeedsContinuousPaint() const override;
  bool Draw(ImGuiIO& io) override;

 private:
  struct PendingToast {
    rex::Achievement achievement;
    std::optional<std::chrono::steady_clock::time_point> visible_since;
    bool sound_played = false;
  };

  void EnsureResourcesLoaded();
  void LoadFonts();
  void DiscoverExtractedAssets();
  void LoadExtractedTextures();
  std::unique_ptr<ImTextureData> LoadPngTexture(const std::filesystem::path& path,
                                                const char* label);
  void PlayUnlockSound() const;

  void DrawOrbBadge(ImDrawList* dl, ImVec2 center, float radius, float scale_x, float alpha) const;
  void DrawTrophyBadge(ImDrawList* dl, ImVec2 center, float radius, float scale_x,
                       float alpha) const;

  rex::ui::IUISystem& ui_;

  mutable std::mutex mutex_;
  std::deque<PendingToast> queue_;
  std::vector<rex::Achievement> preview_catalog_;
  size_t preview_index_ = 0;

  bool resources_initialized_ = false;
  bool f8_was_down_ = false;
  float auto_preview_delay_sec_ = -1.0f;
  bool auto_preview_fired_ = false;
  std::chrono::steady_clock::time_point created_at_;
  ImFont* font_regular_ = nullptr;
  std::unique_ptr<ImTextureData> orb_texture_;
  std::unique_ptr<ImTextureData> trophy_texture_;

  std::filesystem::path sound_wav_path_;
  std::filesystem::path orb_png_path_;
  std::filesystem::path trophy_png_path_;
};
