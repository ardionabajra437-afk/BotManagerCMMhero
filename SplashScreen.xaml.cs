using System;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace CSharpAppLauncher
{
    public partial class SplashScreen : Window
    {
        private const double TrackWidth = 220.0;
        private readonly DispatcherTimer _timer = new();

        public SplashScreen()
        {
            InitializeComponent();
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            var fadeIn = (Storyboard)FindResource("FadeInStoryboard");
            fadeIn?.Begin(this);

            int step = 0;
            double[] fillTargets = { 0, 0.30, 0.55, 0.80, 1.0 };
            string[] statusTexts = { "", "Memuat konfigurasi...", "Memeriksa komponen...", "Menyiapkan interface...", "Siap" };

            _timer.Interval = TimeSpan.FromMilliseconds(400);
            _timer.Tick += (_, _) =>
            {
                step++;
                if (step < fillTargets.Length)
                {
                    StatusText.Text = statusTexts[step];
                    double targetWidth = fillTargets[step] * TrackWidth;
                    var anim = new DoubleAnimation
                    {
                        To = targetWidth,
                        Duration = TimeSpan.FromMilliseconds(350),
                        EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                    };
                    ProgressFill.BeginAnimation(FrameworkElement.WidthProperty, anim);
                }
                else
                {
                    _timer.Stop();
                    Tag = "ready";
                }
            };
            _timer.Start();
        }
    }
}
