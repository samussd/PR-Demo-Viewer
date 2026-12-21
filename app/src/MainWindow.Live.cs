using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace PRDemoViewer
{
    // A row of the tab Live: a round on the air.
    sealed class LiveRow : INotifyPropertyChanged
    {
        public LiveRound Round;
        public string Name { get; set; }

        ImageSource picture;
        public ImageSource Picture
        {
            get { return picture; }
            set { picture = value; Changed(nameof(Picture)); }
        }

        public string Badge => Texts.LiveOnAir(Round.elapsedSec / 60);
        public string Line1 => Demo.WithoutVersion(Round.serverName) + " · " + Texts.LiveStarted(Round.StartedLocal.ToString("HH:mm"));
        public string Line2 => Texts.LiveViewers(Round.viewers) + MainWindow.DelayText(Round.delaySec);
        public Visibility LockShown => Round.locked ? Visibility.Visible : Visibility.Collapsed;
        public string LockTip => Texts.LiveLocked;

        public void Update(LiveRound round)
        {
            Round = round;
            Refresh();
        }

        // Every text again, as after a change of language.
        public void Refresh()
        {
            foreach (string name in new[] { nameof(Badge), nameof(Line1), nameof(Line2), nameof(LockShown), nameof(LockTip) })
                Changed(name);
        }

        void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        public event PropertyChangedEventHandler PropertyChanged;
    }

    // The tab Live: rounds that a relay is carrying while they are played; a round over leaves the list. A
    // round is received into a file of its own, which the viewer plays from its newest moment while it
    // grows. Nothing is kept: the file goes once it is neither arriving nor in the viewer, and the program
    // keeps no list of what was watched.
    public partial class MainWindow
    {
        readonly ObservableCollection<LiveRow> liveRows = new ObservableCollection<LiveRow>();
        readonly DispatcherTimer liveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        int liveTicks;
        Uri relay;                  // the address connected to, or null
        bool badAddress;            // what was typed is no address
        bool listing;               // a request for the list is under way
        bool listed;                // the relay has answered
        bool unreachable;           // its last answer did not come
        LiveDownload download;      // the round being received (or last received), or null
        bool openWhenCaughtUp;      // Watch was pressed: the viewer opens once the start has arrived
        bool reopening;             // the viewer is being closed to open again: its exit is no crash
        bool receivedLive;          // the round received was on the air when it started: following it makes sense
        string gamePath;            // the demo the viewer shows, while it is open
        // The passwords typed for rounds that ask for one, by relay and server: in memory only, gone when the
        // program closes, so following the next round or coming back after a drop asks nothing.
        readonly Dictionary<string, string> livePasswords = new Dictionary<string, string>();
        string openingPath;         // a received round waiting for the viewer before it to close

        bool LiveShown => LiveTab.IsChecked == true;

        void StartLive()
        {
            LiveDownload.Clean(data);
            Closed += (sender, e) =>
            {
                download?.Stop();
                if (download != null && game == null) LiveDownload.Drop(download.Path);    // a viewer still open: the next start
            };
            LiveList.ItemsSource = liveRows;
            Address.TextChanged += (sender, e) => ShowAddressPlaceholder();
            Address.Text = Setting("relay") ?? "";
            HistoryButton.IsEnabled = RelayHistory().Any();
            FollowCheck.IsChecked = Setting("follow") == "on";
            liveTimer.Tick += (sender, e) =>
            {
                // Often while someone looks or follows; once a minute otherwise, for the mark on the tab.
                bool busy = LiveShown || (download != null && FollowCheck.IsChecked == true);
                if (busy || ++liveTicks % 12 == 0) RefreshLive();
            };
            liveTimer.Start();
            relay = Relay.Address(Setting("relay"));        // only an address that answered before
            RefreshLive();
        }

        void ShowLiveTexts()
        {
            LiveTabText.Text = Texts.LiveTab;
            AddressLabel.Text = Texts.LiveAddress;
            AddressPlaceholder.Text = Texts.LiveAddressPlaceholder;
            ShowAddressPlaceholder();
            ConnectButton.Content = Texts.LiveConnect;
            HistoryButton.ToolTip = Texts.LiveHistory;
            AutomationProperties.SetName(HistoryButton, Texts.LiveHistory);
            RetryButton.Content = Texts.LiveTryAgain;
            StopButton.Content = Texts.LiveStop;
            FollowCheck.Content = Texts.LiveFollow;
            FollowCheck.ToolTip = Texts.LiveFollowTip;
            foreach (LiveRow row in liveRows) row.Refresh();
            ShowLiveStatus();
        }

        void ShowAddressPlaceholder() =>
            AddressPlaceholder.Visibility = Address.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        // " · delay 10 min" after the viewers; a round sent as it is played says nothing.
        public static string DelayText(int seconds) => seconds <= 0 ? "" : " · " + Texts.LiveDelay(seconds);

        static long Megabytes(long bytes) => (bytes + 524288) / 1048576;

        void OnTab(object sender, RoutedEventArgs e)
        {
            if (LivePage == null) return;       // still being built
            bool live = LiveShown;
            DemosPage.Visibility = live ? Visibility.Collapsed : Visibility.Visible;
            LivePage.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
            DemoButtons.Visibility = live ? Visibility.Collapsed : Visibility.Visible;
            if (live) RefreshLive();
            ShowDetails();
        }

        // --- The address and the list ---

        void OnConnect(object sender, RoutedEventArgs e) => Connect();

        void OnAddressKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) Connect();
        }

        void Connect()
        {
            Uri address = Relay.Address(Address.Text);
            badAddress = address == null;
            if (address != relay) liveRows.Clear();
            relay = address;
            listed = unreachable = false;
            ShowLiveStatus();
            RefreshLive(Address.Text.Trim());
        }

        // The addresses that answered before, newest first; there is no address by default.
        IEnumerable<string> RelayHistory() => OneEach((Setting("relays") ?? "").Split('|'));

        void RememberRelay(string typed)
        {
            Save("relay", typed);
            Save("relays", string.Join("|", OneEach(new[] { typed }.Concat((Setting("relays") ?? "").Split('|'))).Take(8)));
            HistoryButton.IsEnabled = true;
        }

        // Ways of typing that lead to the same relay count once: the first one is kept.
        static IEnumerable<string> OneEach(IEnumerable<string> typed)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string address in typed)
                if (address.Length > 0 && seen.Add(Relay.Address(address)?.AbsoluteUri ?? address)) yield return address;
        }

        void OnHistory(object sender, RoutedEventArgs e)
        {
            var menu = new ContextMenu
            {
                Style = (Style)FindResource("History"), PlacementTarget = Address, Placement = PlacementMode.Bottom,
                MinWidth = Address.ActualWidth,
            };
            foreach (string address in RelayHistory())
            {
                var item = new MenuItem { Header = address };
                item.Click += (s, a) => { Address.Text = address; Connect(); };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        // Asks the relay for its rounds; remember: what was typed, kept once the relay has answered.
        async void RefreshLive(string remember = null)
        {
            if (relay == null || (listing && remember == null)) return;     // Connect does not wait for the timer's request
            listing = true;
            Uri asked = relay;
            LiveList list = null;
            try
            {
                list = await Relay.List(asked);
            }
            catch (Exception)       // unreachable, or no relay there: the list stays as it was
            {
            }
            listing = false;
            if (asked != relay) return;         // another address meanwhile
            unreachable = list == null;
            if (list != null)
            {
                listed = true;
                if (remember != null) RememberRelay(remember);
                Merge((list.lives ?? new LiveRound[0]).Where(l => !l.finished).ToArray());     // only what is on the air
                FollowNext();
            }
            LiveDot.Visibility = listed && liveRows.Any() ? Visibility.Visible : Visibility.Collapsed;
            ShowLiveStatus();
            if (LiveShown) ShowDetails();
        }

        void Merge(LiveRound[] lives)
        {
            foreach (LiveRow gone in liveRows.Where(r => !lives.Any(l => l.id == r.Round.id)).ToList())
                liveRows.Remove(gone);
            for (int i = 0; i < lives.Length; i++)
            {
                LiveRow row = liveRows.FirstOrDefault(r => r.Round.id == lives[i].id);
                if (row == null)
                {
                    row = NewLiveRow(lives[i]);
                    liveRows.Insert(Math.Min(i, liveRows.Count), row);
                }
                else
                {
                    row.Update(lives[i]);
                    int at = liveRows.IndexOf(row);
                    if (at != i && i < liveRows.Count) liveRows.Move(at, i);
                }
            }
            if (LiveList.SelectedItem == null)
                LiveList.SelectedItem = liveRows.FirstOrDefault(r => download != null && r.Round.id == download.Round.id)
                                        ?? liveRows.FirstOrDefault();
        }

        LiveRow NewLiveRow(LiveRound round)
        {
            var row = new LiveRow { Round = round, Name = pr == null ? round.map : pr.MapName(round.map) };
            if (pr != null) LoadLivePicture(row);
            return row;
        }

        async void LoadLivePicture(LiveRow row) => row.Picture = await Thumbnail(row.Round.map);

        void ShowLiveStatus()
        {
            RetryButton.Visibility = Visibility.Collapsed;
            LiveStatus.Text = "";
            LiveEmpty.Text = "";
            if (relay == null)
            {
                LiveEmpty.Text = badAddress ? Texts.LiveBadAddress : Texts.LiveHint;
                return;
            }
            string address = relay.Authority;
            if (unreachable)
            {
                LiveStatus.Text = Texts.LiveCannotConnect(address);
                RetryButton.Visibility = Visibility.Visible;
            }
            else if (!listed) LiveStatus.Text = Texts.LiveConnecting(address);
            else
            {
                LiveStatus.Text = Texts.LiveConnected(liveRows.Count);
                if (liveRows.Count == 0) LiveEmpty.Text = Texts.LiveNone;
            }
        }

        // --- The selected round ---

        bool Mine(LiveRound round) => download != null && download.Round.id == round.id;

        async void ShowLiveDetails()
        {
            var row = LiveList.SelectedItem as LiveRow;
            Details.Visibility = LiveActions.Visibility = row == null ? Visibility.Collapsed : Visibility.Visible;
            WarningLabel.Text = "";
            if (row == null)
            {
                Picture.Source = null;
                WatchButton.Content = Texts.Watch;
                WatchButton.IsEnabled = false;
                return;
            }

            LiveRound round = row.Round;
            bool mine = Mine(round);
            bool receiving = mine && download.Running;
            MapLabel.Text = row.Name;
            WhenLabel.Text = LiveState(round);
            ServerLabel.Text = row.Line1;
            FileLabel.Text = Texts.LiveViewers(round.viewers) + DelayText(round.delaySec);
            if (round.locked)       // the server asks for a password: the list's lock, and no words
            {
                FileLabel.Inlines.Add(new Run("  "));
                FileLabel.Inlines.Add(new Run(((char)0xE72E).ToString()) { FontFamily = new FontFamily("Segoe MDL2 Assets"), ToolTip = Texts.LiveLocked });
            }
            bool hasMap = pr != null && pr.HasMap(round.map);
            string version = Demo.VersionIn(round.serverName);
            if (pr != null && !hasMap) WarningLabel.Text = Texts.MapMissing(row.Name);
            else if (version != null && pr?.Version != null && version != pr.Version)
                WarningLabel.Text = Texts.OtherVersion(version, pr.Version);

            if (receiving && !download.CaughtUp)
            {
                long first = Math.Max(1, download.FirstSize);
                WatchButton.Content = Texts.LiveWaiting((int)Math.Min(99, 100 * download.Received / first));
                WatchButton.IsEnabled = false;
            }
            else
            {
                WatchButton.Content = game == null ? Texts.Watch : Texts.Running;
                WatchButton.IsEnabled = hasMap && game == null;
            }
            StopButton.Visibility = receiving ? Visibility.Visible : Visibility.Collapsed;

            if (pr == null) { Picture.Source = null; return; }
            ImageSource picture = await LargePicture(pr.MapPicture(round.map));
            if (LiveShown && LiveList.SelectedItem == row) Picture.Source = picture;
        }

        string LiveState(LiveRound round)
        {
            if (Mine(round))
            {
                if (download.Complete) return Texts.LiveRoundOver;
                if (download.Problem == LiveDownload.Trouble.Gone) return Texts.LiveGone;
                if (download.Problem == LiveDownload.Trouble.Refused) return Texts.LiveRefused;
                if (download.Problem == LiveDownload.Trouble.Password) return Texts.LivePasswordWrong;
                if (download.Running)
                    switch (download.Problem)
                    {
                        case LiveDownload.Trouble.Unreachable: return Texts.LiveLost;
                        default:
                            return download.CaughtUp ? Texts.LiveReceiving(Megabytes(download.Received))
                                                     : Texts.LiveCatchingUp(Megabytes(download.Received), Megabytes(download.FirstSize));
                    }
            }
            return Texts.LiveOnAirFor(round.elapsedSec / 60);
        }

        // --- Receiving and watching ---

        void WatchLive()
        {
            var row = LiveList.SelectedItem as LiveRow;
            if (row == null || !WatchButton.IsEnabled) return;
            if (Mine(row.Round) && (download.Complete || download.Running) && File.Exists(download.Path))
            {
                if (download.Complete || download.CaughtUp) OpenReceived();
                return;
            }
            if (row.Round.locked && PasswordFor(relay, row.Round.server) == null)
            {
                string typed = AskLivePassword(row.Round, false);
                if (typed == null) return;
                livePasswords[PasswordKey(relay, row.Round.server)] = typed;
            }
            Receive(row.Round);
        }

        static string PasswordKey(Uri address, string server) => address.AbsoluteUri + "|" + server;

        string PasswordFor(Uri address, string server)
        {
            string password;
            return livePasswords.TryGetValue(PasswordKey(address, server), out password) ? password : null;
        }

        // Null when the player gave up.
        string AskLivePassword(LiveRound round, bool wrong)
        {
            var window = new PasswordWindow(Demo.WithoutVersion(round.serverName), wrong) { Owner = this };
            return window.ShowDialog() == true ? window.Password : null;
        }

        // The relay did not take the password. Forgotten; asked again at once when the player is waiting for
        // the round to open, otherwise the next Watch asks (the round's state says why it stopped).
        void OnWrongPassword()
        {
            LiveDownload refused = download;
            livePasswords.Remove(PasswordKey(refused.Address, refused.Round.server));
            if (!openWhenCaughtUp || game != null) return;
            openWhenCaughtUp = false;
            string typed = AskLivePassword(refused.Round, true);
            if (typed == null || refused != download || refused.Address != relay) return;
            livePasswords[PasswordKey(relay, refused.Round.server)] = typed;
            Receive(refused.Round);
        }

        // Starts receiving a round; the viewer opens once what the relay had has arrived.
        void Receive(LiveRound round)
        {
            if (download != null)
            {
                download.Stop();
                DropReceived(download.Path);
            }
            var started = new LiveDownload(relay, round, data, PasswordFor(relay, round.server));
            download = started;
            receivedLive = !round.finished;
            started.Changed += () => { if (started == download) OnDownloadChanged(); };
            openWhenCaughtUp = true;
            started.Start();
            ShowDetails();
        }

        void OnDownloadChanged()
        {
            if (openWhenCaughtUp && (download.CaughtUp || download.Complete) && download.Problem != LiveDownload.Trouble.Gone)
            {
                openWhenCaughtUp = false;
                OpenReceived();
            }
            if (download.Complete) FollowNext();
            if (!download.Running) DropReceived(download.Path);
            if (!download.Running && download.Problem == LiveDownload.Trouble.Password) OnWrongPassword();
            if (LiveShown) ShowDetails();
        }

        static bool SamePath(string a, string b) => a != null && b != null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        // A received round goes once it is neither arriving nor in the viewer, nor about to be.
        void DropReceived(string path)
        {
            if (path == null) return;
            if (download != null && download.Running && SamePath(download.Path, path)) return;
            if (game != null && SamePath(gamePath, path)) return;          // when the viewer closes (Watch)
            if (SamePath(openingPath, path)) return;
            LiveDownload.Drop(path);
        }

        bool IsReceived(string path) =>
            path != null && path.StartsWith(LiveDownload.Folder(data) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        // The viewer has closed on a received round: unless this program closed it to open another, the
        // player has stopped watching, and the round is no longer received.
        void OnReceivedClosed(string path, bool closedHere)
        {
            if (!closedHere && download != null && SamePath(download.Path, path))
            {
                openWhenCaughtUp = false;
                download.Stop();
            }
            DropReceived(path);
        }

        // Opens the round being received, or received; a viewer still open on the round before it closes first.
        async void OpenReceived()
        {
            if (download == null || pr == null) return;
            LiveDownload opening = download;
            openingPath = opening.Path;
            try
            {
                if (game != null) await CloseGame();
            }
            finally
            {
                openingPath = null;
            }
            if (opening != download) return;
            Demo demo = Demo.Read(opening.Path);
            if (demo == null)
            {
                MessageBox.Show(this, Texts.BadDemo(Path.GetFileName(opening.Path)), Title);
                DropReceived(opening.Path);
                return;
            }
            Watch(demo, !opening.Complete);
            if (game == null) DropReceived(opening.Path);       // it did not open
        }

        // Closes the viewer this program opened, and waits until it is gone.
        async Task CloseGame()
        {
            Process running = game;
            if (running == null) return;
            reopening = true;
            try { running.CloseMainWindow(); }
            catch (InvalidOperationException) { }
            if (!await Task.Run(() => running.WaitForExit(8000)))
                try { running.Kill(); }
                catch (Exception e) when (e is InvalidOperationException || e is Win32Exception) { }
            await Task.Run(() => running.WaitForExit(5000));
            for (int i = 0; i < 100 && game == running; i++) await Task.Delay(50);     // Watch hears of it
        }

        void OnStopLive(object sender, RoutedEventArgs e)
        {
            openWhenCaughtUp = false;
            if (download != null)
            {
                download.Stop();
                DropReceived(download.Path);
            }
            ShowDetails();
        }

        // Checked and Unchecked, so the keyboard and screen readers count too; setting it at the start saves nothing.
        void OnFollow(object sender, RoutedEventArgs e)
        {
            string value = FollowCheck.IsChecked == true ? "on" : "off";
            if (Setting("follow") != value) Save("follow", value);
        }

        // Once the round received is over, the next round of the same server, when one is on the air.
        void FollowNext()
        {
            if (FollowCheck.IsChecked != true || download == null || !download.Complete || !receivedLive || relay == null) return;
            LiveRound last = download.Round;
            LiveRow next = liveRows.FirstOrDefault(r => r.Round.server == last.server && r.Round.id != last.id &&
                                                        !r.Round.finished && r.Round.started >= last.started);
            if (next == null || pr == null || !pr.HasMap(next.Round.map)) return;
            LiveList.SelectedItem = next;
            Receive(next.Round);
        }
    }
}
