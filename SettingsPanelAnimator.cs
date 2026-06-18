using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace CSharpAppLauncher
{
    /// <summary>
    /// Mengelola animasi slide-in/out panel Settings:
    /// overlay dim, window resize + staggered content — semuanya tersinkronisasi.
    /// </summary>
    public class SettingsPanelAnimator
    {
        // ── State ────────────────────────────────────────
        public bool IsOpen { get; private set; }
        public bool IsAnimating { get; private set; }

        // ── Referensi UI ──────────────────────────────────
        private readonly Border _pnlSettingsSide;
        private readonly Border? _pnlSettingsHeader;
        private readonly Border _overlayDim;
        private readonly Grid _rootGrid;
        private readonly Window _window;

        // ── Referensi konten staggered ────────────────────
        private readonly FrameworkElement? _settingsHeader;
        private readonly FrameworkElement? _settingsTabPills;
        private readonly FrameworkElement? _svSettingsTab;

        private const double SettingsWidth = 360;
        private const double OpenDuration = 0.5;
        private const double CloseDuration = 0.35;
        private const double OverlayOpacity = 0.55;

        // Konstanta timing untuk staggered content
        private const double StaggerDelay = 0.12;
        private const double ContentFadeDuration = 0.28;

        public SettingsPanelAnimator(
            Border pnlSettingsSide,
            Border? pnlSettingsHeader,
            Border overlayDim,
            Grid rootGrid,
            Window window,
            FrameworkElement? settingsHeader = null,
            FrameworkElement? settingsTabPills = null,
            FrameworkElement? svSettingsTab = null)
        {
            _pnlSettingsSide = pnlSettingsSide ?? throw new ArgumentNullException(nameof(pnlSettingsSide));
            _pnlSettingsHeader = pnlSettingsHeader;
            _overlayDim = overlayDim ?? throw new ArgumentNullException(nameof(overlayDim));
            _rootGrid = rootGrid ?? throw new ArgumentNullException(nameof(rootGrid));
            _window = window ?? throw new ArgumentNullException(nameof(window));

            _settingsHeader = settingsHeader;
            _settingsTabPills = settingsTabPills;
            _svSettingsTab = svSettingsTab;
        }

        // ── Public API ───────────────────────────────────

        /// <summary>Toggle buka/tutup panel.</summary>
        public void Toggle()
        {
            if (IsAnimating) return;

            if (!IsOpen)
                Open();
            else
                Close();
        }

        /// <summary>Buka panel dengan animasi — panel slide + konten staggered.</summary>
        public void Open()
        {
            IsOpen = true;
            IsAnimating = true;

            /* 1 — Kunci lebar kolom utama agar tidak mengecil */
            if (_rootGrid.ColumnDefinitions.Count > 0)
            {
                double w = _rootGrid.ColumnDefinitions[0].ActualWidth;
                _rootGrid.ColumnDefinitions[0].Width = new GridLength(w);
            }

            /* 2 — Tampilkan elemen */
            if (_pnlSettingsHeader != null)
                _pnlSettingsHeader.Visibility = Visibility.Visible;
            _pnlSettingsSide.Visibility = Visibility.Visible;

            /* 3 — Set konten internal ke opacity 0 (akan di-stagger) */
            SetContentOpacity(0);

            /* 4 — Animasi overlay */
            AnimateOverlay(0, OverlayOpacity, OpenDuration, EasingMode.EaseOut);

            /* 5 — Animasi lebar window */
            AnimateWindowWidth(OpenDuration, EasingMode.EaseOut, expand: true);

            /* 6 — Slide-in panel dari kanan + fade-in panel background */
            AnimatePanelSlide(
                fromX: SettingsWidth, toX: 0,
                fromOpacity: 0, toOpacity: 1,
                duration: OpenDuration,
                easingMode: EasingMode.EaseOut,
                onCompleted: () => IsAnimating = false);

            /* 7 — Staggered content fade-in di atas panel */
            StaggerContentIn();
        }

        /// <summary>Tutup panel dengan animasi — konten fade-out dulu, lalu panel slide-out.</summary>
        public void Close()
        {
            IsOpen = false;
            IsAnimating = true;

            /* 1 — Animasi overlay */
            AnimateOverlay(OverlayOpacity, 0, CloseDuration, EasingMode.EaseIn);

            /* 2 — Fade-out konten secara staggered (reverse) */
            StaggerContentOut(() =>
            {
                /* 3 — Setelah konten fade, slide panel keluar */
                AnimateWindowWidth(CloseDuration, EasingMode.EaseInOut, expand: false);

                AnimatePanelSlide(
                    fromX: 0, toX: SettingsWidth,
                    fromOpacity: 1, toOpacity: 0,
                    duration: CloseDuration,
                    easingMode: EasingMode.EaseIn,
                    onCompleted: OnCloseCompleted);
            });
        }

        // ── Staggered Content ────────────────────────────

        private void SetContentOpacity(double opacity)
        {
            if (_settingsHeader != null) _settingsHeader.Opacity = opacity;
            if (_settingsTabPills != null) _settingsTabPills.Opacity = opacity;
            if (_svSettingsTab != null) _svSettingsTab.Opacity = opacity;
        }

        /// <summary>Fade-in konten panel secara staggered.</summary>
        private void StaggerContentIn()
        {
            // Grup 1: Header (title + close button) — delay terpendek
            if (_settingsHeader != null)
            {
                var anim = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(ContentFadeDuration))
                {
                    BeginTime = TimeSpan.FromSeconds(StaggerDelay * 0.5),
                    EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
                };
                _settingsHeader.BeginAnimation(UIElement.OpacityProperty, anim);
            }

            // Grup 2: Tab pills (Global / Setelan Bot)
            if (_settingsTabPills != null)
            {
                var anim = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(ContentFadeDuration))
                {
                    BeginTime = TimeSpan.FromSeconds(StaggerDelay * 1.2),
                    EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
                };
                _settingsTabPills.BeginAnimation(UIElement.OpacityProperty, anim);
            }

            // Grup 3: ScrollViewer (konten tab) — delay terpanjang
            if (_svSettingsTab != null)
            {
                var anim = new DoubleAnimation(0, 1, TimeSpan.FromSeconds(ContentFadeDuration))
                {
                    BeginTime = TimeSpan.FromSeconds(StaggerDelay * 2.0),
                    EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseOut }
                };
                _svSettingsTab.BeginAnimation(UIElement.OpacityProperty, anim);
            }
        }

        /// <summary>Fade-out konten secara staggered (reverse order), lalu panggil callback.</summary>
        private void StaggerContentOut(Action onComplete)
        {
            int totalElements = 0;
            if (_svSettingsTab != null) totalElements++;
            if (_settingsTabPills != null) totalElements++;
            if (_settingsHeader != null) totalElements++;

            if (totalElements == 0)
            {
                onComplete();
                return;
            }

            int completedCount = 0;

            // Grup 3 (reverse): ScrollViewer — fade out pertama
            if (_svSettingsTab != null)
            {
                var anim = new DoubleAnimation(1, 0, TimeSpan.FromSeconds(0.15))
                {
                    EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseIn }
                };
                anim.Completed += (_, _) =>
                {
                    completedCount++;
                    if (completedCount >= totalElements) onComplete();
                };
                _svSettingsTab.BeginAnimation(UIElement.OpacityProperty, anim);
            }

            // Grup 2 (reverse): Tab pills — setelah sedikit delay
            if (_settingsTabPills != null)
            {
                var anim = new DoubleAnimation(1, 0, TimeSpan.FromSeconds(0.15))
                {
                    BeginTime = TimeSpan.FromSeconds(0.05),
                    EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseIn }
                };
                anim.Completed += (_, _) =>
                {
                    completedCount++;
                    if (completedCount >= totalElements) onComplete();
                };
                _settingsTabPills.BeginAnimation(UIElement.OpacityProperty, anim);
            }

            // Grup 1 (reverse): Header — fade out terakhir
            if (_settingsHeader != null)
            {
                var anim = new DoubleAnimation(1, 0, TimeSpan.FromSeconds(0.15))
                {
                    BeginTime = TimeSpan.FromSeconds(0.10),
                    EasingFunction = new QuinticEase { EasingMode = EasingMode.EaseIn }
                };
                anim.Completed += (_, _) =>
                {
                    completedCount++;
                    if (completedCount >= totalElements) onComplete();
                };
                _settingsHeader.BeginAnimation(UIElement.OpacityProperty, anim);
            }
        }

        // ── Private helpers ──────────────────────────────

        private void AnimateOverlay(double from, double to, double duration, EasingMode easing,
            Action? onCompleted = null)
        {
            _overlayDim.Visibility = Visibility.Visible;

            var anim = new DoubleAnimation(from, to, TimeSpan.FromSeconds(duration))
            {
                EasingFunction = new QuinticEase { EasingMode = easing }
            };
            if (onCompleted != null)
                anim.Completed += (_, _) => onCompleted();
            _overlayDim.BeginAnimation(Border.OpacityProperty, anim);
        }

        private void AnimateWindowWidth(double duration, EasingMode easing, bool expand)
        {
            if (_window.WindowState != WindowState.Normal) return;

            double currentW = _window.ActualWidth;
            double targetW = expand ? currentW + SettingsWidth : currentW - SettingsWidth;

            var anim = new DoubleAnimation(currentW, targetW, TimeSpan.FromSeconds(duration))
            {
                EasingFunction = new QuinticEase { EasingMode = easing }
            };
            anim.Completed += (_, _) =>
            {
                _window.BeginAnimation(Window.WidthProperty, null);
                _window.Width = targetW;
            };
            _window.BeginAnimation(Window.WidthProperty, anim);
        }

        private void AnimatePanelSlide(double fromX, double toX,
            double fromOpacity, double toOpacity,
            double duration, EasingMode easingMode,
            Action? onCompleted = null)
        {
            _pnlSettingsSide.RenderTransform = new TranslateTransform(fromX, 0);

            var slideAnim = new DoubleAnimation(fromX, toX, TimeSpan.FromSeconds(duration))
            {
                EasingFunction = new QuinticEase { EasingMode = easingMode }
            };
            if (onCompleted != null)
                slideAnim.Completed += (_, _) => onCompleted();

            var fadeDuration = toOpacity > fromOpacity
                ? duration * 0.8  // fade-in lebih cepat
                : duration * 0.7; // fade-out lebih cepat

            var fadeAnim = new DoubleAnimation(fromOpacity, toOpacity, TimeSpan.FromSeconds(fadeDuration))
            {
                EasingFunction = new QuinticEase { EasingMode = easingMode }
            };

            _pnlSettingsSide.RenderTransform.BeginAnimation(TranslateTransform.XProperty, slideAnim);
            _pnlSettingsSide.BeginAnimation(Border.OpacityProperty, fadeAnim);
        }

        private void OnCloseCompleted()
        {
            // Semua cleanup dalam satu callback — tidak ada race condition
            _overlayDim.Visibility = Visibility.Collapsed;
            _pnlSettingsSide.Visibility = Visibility.Collapsed;
            if (_pnlSettingsHeader != null)
                _pnlSettingsHeader.Visibility = Visibility.Collapsed;

            // Reset content opacities untuk next open
            SetContentOpacity(1);

            if (_rootGrid.ColumnDefinitions.Count > 0)
                _rootGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);

            IsAnimating = false;
        }
    }
}
