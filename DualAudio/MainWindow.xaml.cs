using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DualAudio.Core;

namespace DualAudio
{
    public partial class MainWindow : Window
    {
        private bool isDarkTheme = true;
        private List<AudioDeviceModel> _allAvailableDevices;
        private AudioRouter _audioRouter = new AudioRouter();
        private bool _isRouting = false;

        public ObservableCollection<DeviceCardViewModel> AudioCards { get; set; }

        public MainWindow()
        {
            InitializeComponent();

            _allAvailableDevices = AudioManager.GetActiveOutputDevices();
            AudioCards = new ObservableCollection<DeviceCardViewModel>();
            DevicesList.ItemsSource = AudioCards;

            AddCard();
            AddCard();
        }

        // Кнопка "+"
        private void AddDevice_Click(object sender, RoutedEventArgs e)
        {
            AddCard();
        }

        private void AddCard()
        {
            int nextNumber = AudioCards.Count + 1;
            AudioCards.Add(new DeviceCardViewModel
            {
                Title = $"Гарнитура {nextNumber}",
                AvailableDevices = _allAvailableDevices,
                SelectedDevice = _allAvailableDevices.Count >= nextNumber
                                 ? _allAvailableDevices[nextNumber - 1]
                                 : (_allAvailableDevices.Count > 0 ? _allAvailableDevices[0] : null)
            });
        }

        // Кнопка "Х" на карточке
        private void RemoveDevice_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is DeviceCardViewModel cardToRemove)
            {
                AudioCards.Remove(cardToRemove);

                // Пересчитываем названия
                for (int i = 0; i < AudioCards.Count; i++)
                {
                    AudioCards[i].Title = $"Гарнитура {i + 1}";
                }

                DevicesList.Items.Refresh();
            }
        }

        // Кнопка "РАЗДЕЛИТЬ ЗВУК"
        private void StartSync_Click(object sender, RoutedEventArgs e)
        {
            if (!_isRouting)
            {
                // Берем не просто устройства, а целые карточки, чтобы узнать их текущую громкость
                var activeCards = AudioCards.Where(c => c.SelectedDevice != null).ToList();

                if (activeCards.Count > 0)
                {
                    var devices = activeCards.Select(c => c.SelectedDevice.Device).ToList();
                    _audioRouter.StartRouting(devices);

                    // Сразу применяем громкость с ползунков для каждого устройства
                    foreach (var card in activeCards)
                    {
                        _audioRouter.SetVolume(card.SelectedDevice.Device, card.Volume);
                    }

                    _isRouting = true;
                    SyncButton.Content = "ОСТАНОВИТЬ";
                }
            }
            else
            {
                _audioRouter.StopRouting();
                _isRouting = false;
                SyncButton.Content = "РАЗДЕЛИТЬ ЗВУК";
            }
        }

        // Событие при движении ползунка громкости
        private void VolSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (sender is Slider slider && slider.DataContext is DeviceCardViewModel card)
            {
                card.Volume = e.NewValue;
                if (card.SelectedDevice != null)
                {
                    // Отправляем новую громкость прямо в движок NAudio
                    _audioRouter.SetVolume(card.SelectedDevice.Device, card.Volume);
                }
            }
        }

        // Перетаскивание
        private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        }

        // Закрытие окна
        private void Close_Click(object sender, RoutedEventArgs e)
        {
            _audioRouter.Dispose();
            Application.Current.Shutdown();
        }

        // Переключение темы
        private void ThemeToggle_Click(object sender, RoutedEventArgs e)
        {
            isDarkTheme = !isDarkTheme;
            ApplyTheme(isDarkTheme);
        }

        private void ApplyTheme(bool isDark)
        {
            var res = this.Resources;
            if (isDark)
            {
                res["BgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1f031e"));
                res["CardBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#2f0a2d"));
                res["AccentBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#ff85ca"));
                res["TrackInactiveBrush"] = new SolidColorBrush(Color.FromArgb(51, 255, 133, 202));
                res["TextPrimaryBrush"] = new SolidColorBrush(Colors.White);
                res["BtnBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#ff85ca"));
                res["BtnTextBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#1f031e"));
            }
            else
            {
                res["BgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#fff3f9"));
                res["CardBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#ffebf7"));
                res["AccentBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#bd1585"));
                res["TrackInactiveBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#fff3f9"));
                res["TextPrimaryBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3b0028"));
                res["BtnBgBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#bd1585"));
                res["BtnTextBrush"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#3b0028"));
            }
        }
    }
}