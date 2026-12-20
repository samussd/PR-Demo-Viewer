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
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace PRDemoViewer
{
    // A row of the tab Live: a round on the air, or over a short while ago.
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

        public string Badge => Round.finished ? Texts.LiveOver : Texts.LiveOnAir(Round.elapsedSec / 60);
        public Brush BadgeBrush => Brush(Round.finished ? "Soft" : "Live");
        public string Line1 => Demo.WithoutVersion(Round.serverName) + " · " + Texts.LiveStarted(Round.StartedLocal.ToString("HH:mm"));
        public bool Receiving;      // this program is one of its viewers: then "full" is no news
        bool Full => Round.Full && !Receiving;
        public string Line2 => Full ? Texts.LiveFull(Round.viewers, Round.limit)
                                    : Texts.LiveViewers(Round.viewers) + " · " + MainWindow.DelayText(Round.delaySec);
        public Brush Line2Brush => Brush(Full ? "Warn" : "Soft");

        static Brush Brush(string name) => (Brush)Application.Current.FindResource(name);

        public void Update(LiveRound round)
        {
            Round = round;
            Refresh();
        }

        // Every text again, as after a change of language.
        public void Refresh()
        {
            foreach (string name in new[] { nameof(Badge), nameof(BadgeBrush), nameof(Line1), nameof(Line2), nameof(Line2Brush) })
                Changed(name);
        }

        void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        public event PropertyChangedEventHandler PropertyChanged;
    }

    // The tab Live: rounds that a relay is carrying while they are played. A round is received into a
    // file of its own and opened in the viewer as any demo: a copy of what has arrived, played from a
    // minute before its end. The file goes on growing, and "Open again" opens what arrived since.
    public partial class MainWindow
    {
        const int StartBeforeEnd = 60;      // seconds: the viewer opens this long before the newest moment arrived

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

        bool LiveShown => LiveTab.IsChecked == true;

        void StartLive()
        {
            LiveList.ItemsSource = liveRows;
            Address.Text = Setting("relay") ?? Relay.Default;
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

        public static string DelayText(int seconds) => seconds <= 0 ? Texts.LiveNoDelay : Texts.LiveDelay(seconds);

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

        IEnumerable<string> RelayHistory() => OneEach((Setting("relays") ?? "").Split('|').Concat(new[] { Relay.Default }));

        void RememberRelay(string typed)
        {
            Save("relay", typed);
            Save("relays", string.Join("|", OneEach(new[] { typed }.Concat((Setting("relays") ?? "").Split('|'))).Take(8)));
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
                Merge(list.lives ?? new LiveRound[0]);
                FollowNext();
            }
            LiveDot.Visibility = listed && liveRows.Any(r => !r.Round.finished) ? Visibility.Visible : Visibility.Collapsed;
            ShowLiveStatus();
            if (LiveShown) ShowDetails();
        }

        void Merge(LiveRound[] lives)
        {
            foreach (LiveRow gone in liveRows.Where(r => !lives.Any(l => l.id == r.Round.id)).ToList())
                liveRows.Remove(gone);
            for (int i = 0; i < lives.Length; i++)
            {
                bool receiving = Mine(lives[i]) && download.Running;
                LiveRow row = liveRows.FirstOrDefault(r => r.Round.id == lives[i].id);
                if (row == null)
                {
                    row = NewLiveRow(lives[i]);
                    row.Receiving = receiving;
                    liveRows.Insert(Math.Min(i, liveRows.Count), row);
                }
                else
                {
                    row.Receiving = receiving;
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
                LiveStatus.Text = Texts.LiveConnected(liveRows.Count(r => !r.Round.finished));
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
            WatchButton.ToolTip = null;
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
            bool complete = mine && download.Complete;
            MapLabel.Text = row.Name;
            WhenLabel.Text = LiveState(round);
            ServerLabel.Text = row.Line1;
            FileLabel.Text = Texts.LiveViewersOf(round.viewers, round.limit) + " · " + DelayText(round.delaySec);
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
            else if ((receiving || complete) && game != null)
            {
                WatchButton.Content = Texts.LiveOpenAgain;
                WatchButton.ToolTip = Texts.LiveOpenAgainTip;
                WatchButton.IsEnabled = true;
            }
            else
            {
                WatchButton.Content = game == null ? Texts.Watch : Texts.Running;
                WatchButton.IsEnabled = hasMap && game == null && (complete || receiving || !round.Full);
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
                if (download.Running)
                    switch (download.Problem)
                    {
                        case LiveDownload.Trouble.Full: return Texts.LiveFullRetrying;
                        case LiveDownload.Trouble.TooMany: return Texts.LiveTooMany;
                        case LiveDownload.Trouble.Unreachable: return Texts.LiveLost;
                        default:
                            return download.CaughtUp ? Texts.LiveReceiving(Megabytes(download.Received))
                                                     : Texts.LiveCatchingUp(Megabytes(download.Received), Megabytes(download.FirstSize));
                    }
            }
            return round.finished ? Texts.LiveOver : Texts.LiveOnAirFor(round.elapsedSec / 60);
        }

        // --- Receiving and watching ---

        void WatchLive()
        {
            var row = LiveList.SelectedItem as LiveRow;
            if (row == null || !WatchButton.IsEnabled) return;
            if (Mine(row.Round) && (download.Complete || download.Running))
            {
                if (download.Complete || download.CaughtUp) OpenReceived();
                return;
            }
            Receive(row.Round);
        }

        // Starts receiving a round; the viewer opens once what the relay had has arrived.
        void Receive(LiveRound round)
        {
            download?.Stop();
            var started = new LiveDownload(relay, round, data);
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
            if (download.Complete)
            {
                Fill();             // a whole demo now, with its length
                FollowNext();
            }
            else ShowInDemos();
            if (LiveShown) ShowDetails();
        }

        // The round being received, in the tab Demos too.
        void ShowInDemos()
        {
            Row row = rows.FirstOrDefault(r => string.Equals(r.Demo.Path, download.Path, StringComparison.OrdinalIgnoreCase));
            if (row == null && File.Exists(download.Path))
            {
                Demo demo = Demo.Read(download.Path);
                if (demo != null) rows.Insert(0, row = NewRow(demo));
            }
            foreach (Row each in rows)
            {
                bool receiving = IsReceiving(each.Demo.Path);
                if (each.Receiving && !receiving)       // stopped: its size and length as it is now
                {
                    Demo now = Demo.Read(each.Demo.Path);
                    if (now != null) each.Demo = now;
                    LoadDuration(each);
                }
                each.Receiving = receiving;
            }
        }

        bool IsReceiving(string path) =>
            download != null && download.Running && string.Equals(path, download.Path, StringComparison.OrdinalIgnoreCase);

        // The folders where rounds were received, one per server.
        IEnumerable<string> LiveFolders()
        {
            string folder = LiveDownload.Folder(data);
            return Directory.Exists(folder) ? Directory.GetDirectories(folder) : new string[0];
        }

        // Opens what has arrived of the round being received; a viewer already open closes first.
        async void OpenReceived()
        {
            if (download == null || pr == null) return;
            LiveDownload opening = download;
            bool following = game != null;      // someone watching goes on near the newest moment, even once it is over
            if (following) await CloseGame();
            if (opening != download) return;
            string path;
            try
            {
                path = opening.Snapshot(data);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                MessageBox.Show(this, e.Message, Title);
                return;
            }
            Demo demo = Demo.Read(path);
            if (demo == null) { MessageBox.Show(this, Texts.BadDemo(Path.GetFileName(opening.Path)), Title); return; }
            Watch(demo, opening.Complete && !following ? -1 : StartBeforeEnd);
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
            download?.Stop();
            if (download != null) ShowInDemos();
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
