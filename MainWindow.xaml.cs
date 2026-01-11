using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using LiveCharts;
using LiveCharts.Wpf;

namespace Uptime
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        List<Session> Sessions = new List<Session>();

        TimeSpan totalUptime = new TimeSpan();
        TimeSpan EarliestDayAgo;

        public SeriesCollection ColumnSeriesCollection { get; set; }
        public string[] Labels { get; set; }
        public Func<double, string> Formatter { get; set; }

        public MainWindow()
        {
            InitializeComponent();

            ColumnSeriesCollection = new SeriesCollection()
            {
                new ColumnSeries
                {
                    Title = "Power on time",
                    DataLabels = true,
                    // Need to initialize with empty values to prevent errors
                    Values = new ChartValues<double> { }
                },

                new ColumnSeries
                {
                    Title = "Sleep time",
                    DataLabels = true,
                    // Need to initialize with empty values to prevent errors
                    Values = new ChartValues<double> { }
                }
            };
            Formatter = value => value.ToString("N") + "h";
            DataContext = this;

            ReadSessionsFromEvents();

            // Update ComboBox
            EarliestDayAgo = DateTime.Now - Sessions.Last().StartedAt;
            cmbDays.Items.Add($"Last {Math.Floor(EarliestDayAgo.TotalDays)} days");

            UpdateDisplayedStats(days: 7);
        }

        public void UpdateDisplayedStats(int days)
        {
            UpdateTextInfo(days);
            UpdateChart(days);
        }

        public void UpdateTextInfo(int days)
        {
            var sessions = Sessions.Where(x => x.StartedAt.AddDays(days) > DateTime.Now).ToList();

            TimeSpan uptime = TimeSpan.FromMinutes(sessions.Sum(x => x.PowerOnDuration.TotalMinutes));
            Console.WriteLine(days);
            TimeSpan avgUptime = TimeSpan.FromMinutes(sessions.Sum(x => x.PowerOnDuration.TotalMinutes) / sessions.Count);

            //Last7DaysTime.Text = $"{Math.Floor(last7daysUptime.TotalHours)} hours";
            Last7DaysTime.Text = FormatDuration(uptime, true);

            TextBckAverage.Text = FormatDuration(avgUptime, true);

            /*Console.WriteLine($"{sessions.Count} sessions in last 7 days, a total power on time of {uptime.TotalHours} hours and {uptime.Minutes} minutes");
            Console.WriteLine($"Total uptime SINCE START OF LOGS is {Math.Floor(totalUptime.TotalDays)} days and {totalUptime.Hours} hours (total of {Math.Floor(totalUptime.TotalHours)} hours)");*/
        }

        public void UpdateChart(int days)
        {
            // Periods represent days (for now?)
            var periods = new List<Period>();

            ColumnSeriesCollection[0].Values.Clear();
            ColumnSeriesCollection[1].Values.Clear();

            for (int i = days - 1; i >= 0; i--)
            {
                var date = DateTime.Now.Date.AddDays(-i);
                var period = new Period
                {
                    StartedAt = date,
                    EndedAt = date.AddDays(1).AddSeconds(-1)
                };
                var sessionsInDay = Sessions.Where(x => SessionIsInPeriod(x, period) != SessionInPeriod.Not).ToList();

                foreach (var session in sessionsInDay)
                {
                    var sessionInPeriod = SessionIsInPeriod(session, period);
                    period.SessionCount++;
                    switch (sessionInPeriod)
                    {
                        case SessionInPeriod.StartOnly:
                            if (session.IsCurrent)
                                period.PowerOnDuration += DateTime.Now - session.StartedAt;
                            else
                                period.PowerOnDuration += period.EndedAt - session.StartedAt;
                            break;
                        case SessionInPeriod.EndOnly:
                            period.PowerOnDuration += (session.EndedAt ?? DateTime.Now) - period.StartedAt;
                            break;
                        case SessionInPeriod.Both:
                            period.PowerOnDuration += session.PowerOnDuration;
                            period.SleepDuration += session.SleepDuration;
                            break;
                        case SessionInPeriod.Fully:
                            period.PowerOnDuration = new TimeSpan(24, 0, 0);
                            break;
                    }

                    Console.WriteLine($"Session: {session.StartedAt} ---  {session.EndedAt}");
                    Console.WriteLine($"Session In Period: {sessionInPeriod}");
                    Console.WriteLine($"Duration: {period.PowerOnDuration}");
                }

                ColumnSeriesCollection[0].Values.Add(period.PowerOnDuration.TotalHours);

                ColumnSeriesCollection[1].Values.Add(period.SleepDuration.TotalHours);

                periods.Add(period);
            }
            Labels = new string[] { };
            Labels = periods.Select(x => x.StartedAt.ToString("yyyy. MM. dd, dddd")).ToArray();

            // DataContext needs to be set to something different, then back to "this" for labels to update (??)
            DataContext = null;
            DataContext = this;
        }

        public void ReadSessionsFromEvents()
        {

            Console.WriteLine("Retrieving events...");
            EventLog log = new("System");
            var entries = log.Entries
                .Cast<EventLogEntry>()
                .Where(x =>
                    // Event logger start / stop
                    x.EventID == 6005 || x.EventID == 6006 ||
                    // Enter / exit sleep mode
                    x.EventID == 42 || x.EventID == 1
                    )
                .ToList();
            // Reverse so the newest is first
            entries.Reverse();

            Console.WriteLine($"Found {entries.Count} entries");

            var latestStartupEntry = entries.First(x => x.EventID == 6005);

            Sessions.Add(new Session
            {
                StartedAt = latestStartupEntry.TimeWritten,
                PowerOnDuration = DateTime.Now - latestStartupEntry.TimeWritten,
                IsCurrent = true
            });

            totalUptime += DateTime.Now - latestStartupEntry.TimeWritten;

            // Search for all shutdowns, then search for it's related startup
            // Searching for shutdowns first ensures only intervals are used where the computer was shutdown properly (and therefore shutdown was logged)
            foreach (var shutdownEntry in entries.Where(x => x.EventID == 6006))
            {
                try
                {
                    var shutdownEntryIndex = entries.IndexOf(shutdownEntry);
                    var lastSleepEndIndex = shutdownEntryIndex;

                    TimeSpan sleepDuration = new TimeSpan();

                    while (true)
                    {
                        var sleepEndEntry = entries.GetRange(lastSleepEndIndex, entries.Count - lastSleepEndIndex)
                            .FirstOrDefault(x => x.EventID == 1 && x.Source == "Microsoft-Windows-Power-Troubleshooter");


                        if (sleepEndEntry == null)
                        {
                            break;
                        }

                        var sleepEndEntryIndex = entries.IndexOf(sleepEndEntry);
                        var sleepStartEntry = entries.GetRange(sleepEndEntryIndex, entries.Count - sleepEndEntryIndex).FirstOrDefault(x => x.EventID == 42);
                        if (sleepStartEntry != null)
                        {
                            sleepDuration = sleepEndEntry.TimeWritten - sleepStartEntry.TimeWritten;
                        }

                        lastSleepEndIndex = sleepEndEntryIndex + 1;
                    }
                    var startupEntry = entries.GetRange(shutdownEntryIndex, entries.Count - shutdownEntryIndex).First(x => x.EventID == 6005);
                    TimeSpan uptime = shutdownEntry.TimeWritten - startupEntry.TimeWritten;
                    totalUptime += uptime;

                    Sessions.Add(new Session
                    {
                        StartedAt = startupEntry.TimeWritten,
                        PowerOnDuration = uptime,
                        SleepDuration = sleepDuration
                    });

                    // Console.WriteLine($"{startupEntry.TimeWritten} : {Math.Floor(uptime.TotalHours)} hours and {uptime.Minutes} minutes");
                }
                catch (InvalidOperationException) // Can be thrown if no startupEntry was found - just skip that session and continue
                {
                    continue;
                }
            }
        }

        string FormatDuration(TimeSpan timeSpan, bool longFormat)
        {
            string durationString = "";

            if (timeSpan.TotalDays > 1)
            {
                durationString += Math.Floor(timeSpan.TotalDays) + (longFormat ? " days " : "d ");
            }

            if (timeSpan.Hours > 1)
            {
                durationString += timeSpan.Hours + (longFormat ? " hours " : "h ");
            }

            if (timeSpan.Minutes > 1)
            {
                durationString += timeSpan.Minutes + (longFormat ? " minutes " : "m ");
            }

            return durationString.TrimEnd(); ;
        }

        SessionInPeriod SessionIsInPeriod(Session session, Period period)
        {
            bool startInPeriod = session.StartedAt > period.StartedAt && session.StartedAt < period.EndedAt;
            bool endInPeriod = session.EndedAt > period.StartedAt && session.EndedAt < period.EndedAt;

            if (session.StartedAt < period.StartedAt && session.EndedAt > period.EndedAt)
            {
                return SessionInPeriod.Fully;
            }


            if (startInPeriod && endInPeriod)
            {
                return SessionInPeriod.Both;
            }

            if (startInPeriod)
            {
                return SessionInPeriod.StartOnly;
            }
            if (endInPeriod)
            {
                return SessionInPeriod.EndOnly;
            }

            return SessionInPeriod.Not;
        }

        private void ComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            int days;
            if (cmbDays.SelectedItem == cmbDaysItem_30days)
            {
                days = 30;
            }
            else if (cmbDays.SelectedItem == cmbDaysItem_7days)
            {
                days = 7;
            }
            else
            {
                days = (int)EarliestDayAgo.TotalDays;
            }

            if (this.IsLoaded)
                UpdateDisplayedStats(days);
        }
    }

    enum SessionInPeriod
    {
        Not,
        StartOnly,
        EndOnly,
        Both,
        Fully
    }
}
