using PCInfo.Core;
using PCInfo.Core.Metrics;

namespace PCInfo.Tests
{
    public class SchedulerTests
    {
        private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);

        private sealed class FakeTime : TimeProvider
        {
            private long ticks;

            public override long TimestampFrequency => TimeSpan.TicksPerSecond;
            public override long GetTimestamp() => ticks;
            public void Advance(TimeSpan by) => ticks += by.Ticks;
        }

        private sealed class FakeSensor(string id, double seconds = 1) : ISensorProvider
        {
            public int Calls;
            public Action<MetricWriter>? OnSample;

            public string Id => id;
            public TimeSpan DefaultInterval => TimeSpan.FromSeconds(seconds);
            public IReadOnlyList<MetricDescriptor> Metrics { get; } =
                [new(id + ".value", id, MetricUnit.Percent)];

            public void Sample(MetricWriter writer)
            {
                Calls++;

                if (OnSample != null)
                    OnSample(writer);
                else
                    writer.Set(id + ".value", Calls);
            }
        }

        private sealed class FakeDevices(string id) : IDeviceProvider
        {
            public Func<IReadOnlyList<WirelessDevice>> OnRead = () => [Device("기기")];

            public string Id => id;
            public TimeSpan DefaultInterval => OneSecond;
            public IReadOnlySet<string>? Allowed;

            public IReadOnlyList<WirelessDevice> Read(IReadOnlySet<string>? allowedIds)
            {
                Allowed = allowedIds;
                return OnRead();
            }
        }

        private static WirelessDevice Device(string name) =>
            new(name, name, ConnectionType.Bluetooth, 50, true);

        private readonly FakeTime time = new();
        private readonly MetricStore store = new();

        private Scheduler Create(
            IEnumerable<ISensorProvider> sensors,
            IEnumerable<IDeviceProvider>? devices = null) =>
            new(store, sensors, devices ?? [], time);

        // 1초씩 시간을 보내며 실행
        private void RunFor(Scheduler scheduler, int seconds)
        {
            for (int i = 0; i < seconds; i++)
            {
                time.Advance(OneSecond);
                scheduler.RunDue();
            }
        }

        [Fact]
        public void RunsOnlyProvidersOfDisplayedMetrics()
        {
            var shown = new FakeSensor("a");
            var hidden = new FakeSensor("b");
            using Scheduler scheduler = Create([shown, hidden]);

            scheduler.SetDisplayed(["a.value"], false);
            scheduler.RunDue();

            Assert.Equal(1, shown.Calls);
            Assert.Equal(0, hidden.Calls);
        }

        [Fact]
        public void FollowsEachInterval()
        {
            var fast = new FakeSensor("fast", 1);
            var slow = new FakeSensor("slow", 5);
            using Scheduler scheduler = Create([fast, slow]);

            scheduler.SetDisplayed(["fast.value", "slow.value"], false);
            scheduler.RunDue();
            RunFor(scheduler, 10);

            Assert.Equal(11, fast.Calls);
            Assert.Equal(3, slow.Calls);
        }

        // 서로 다른 때에 켜도 같은 시각에 깨어나야 한다
        [Fact]
        public void AlignsProvidersToSameMoment()
        {
            using Scheduler scheduler = Create([new FakeSensor("a"), new FakeSensor("b")]);

            scheduler.SetDisplayed(["a.value"], false);
            scheduler.RunDue();
            time.Advance(TimeSpan.FromSeconds(0.3));
            scheduler.SetDisplayed(["a.value", "b.value"], false);

            Assert.Equal(TimeSpan.FromSeconds(0.7), scheduler.RunDue());
        }

        [Fact]
        public void WaitsForeverWhenNothingIsDisplayedOrPaused()
        {
            var sensor = new FakeSensor("a");
            using Scheduler scheduler = Create([sensor]);

            Assert.Null(scheduler.RunDue());

            scheduler.SetDisplayed(["a.value"], false);
            scheduler.SetPaused(true);

            Assert.Null(scheduler.RunDue());
            Assert.Equal(0, sensor.Calls);
        }

        [Fact]
        public void ReadsImmediatelyAfterResumeAndRefresh()
        {
            var sensor = new FakeSensor("a", 60);
            using Scheduler scheduler = Create([sensor]);
            scheduler.SetDisplayed(["a.value"], false);
            scheduler.RunDue();

            scheduler.SetPaused(true);
            scheduler.SetPaused(false);
            scheduler.RunDue();
            Assert.Equal(2, sensor.Calls);

            scheduler.RequestRefresh();
            scheduler.RunDue();
            Assert.Equal(3, sensor.Calls);
        }

        [Fact]
        public void FailureAffectsOnlyThatProviderAndBacksOff()
        {
            var good = new FakeSensor("good");
            var bad = new FakeSensor("bad")
            {
                OnSample = _ => throw new InvalidOperationException()
            };
            using Scheduler scheduler = Create([bad, good]);

            scheduler.SetDisplayed(["good.value", "bad.value"], false);
            scheduler.RunDue();
            RunFor(scheduler, 30);

            Assert.Equal(31, good.Calls);
            Assert.InRange(bad.Calls, 2, 6);
            Assert.Equal(31, store.Current.Values["good.value"]);
            Assert.Null(store.Current.Values["bad.value"]);
        }

        [Fact]
        public void RecoversNormalIntervalAfterSuccess()
        {
            bool fail = true;
            var sensor = new FakeSensor("a")
            {
                OnSample = w =>
                {
                    if (fail)
                        throw new InvalidOperationException();
                    w.Set("a.value", 7);
                }
            };
            using Scheduler scheduler = Create([sensor]);
            scheduler.SetDisplayed(["a.value"], false);
            scheduler.RunDue();

            fail = false;
            RunFor(scheduler, 4);
            Assert.Equal(7, store.Current.Values["a.value"]);

            int before = sensor.Calls;
            RunFor(scheduler, 3);
            Assert.Equal(before + 3, sensor.Calls);
        }

        [Fact]
        public void HidingMetricRemovesItsValue()
        {
            using Scheduler scheduler = Create([new FakeSensor("a")], [new FakeDevices("d")]);
            scheduler.SetDisplayed(["a.value"], true);
            scheduler.RunDue();
            Assert.Single(store.Current.Values);
            Assert.NotNull(store.Current.Devices);

            scheduler.SetDisplayed([], false);
            scheduler.RunDue();

            Assert.Empty(store.Current.Values);
            Assert.Null(store.Current.Devices);
        }

        [Fact]
        public void DiscardsResultWhenHiddenWhileRunning()
        {
            Scheduler? scheduler = null;
            var sensor = new FakeSensor("a")
            {
                OnSample = w =>
                {
                    w.Set("a.value", 1);
                    scheduler!.SetDisplayed([], false);
                }
            };
            scheduler = Create([sensor]);

            using (scheduler)
            {
                scheduler.SetDisplayed(["a.value"], false);
                scheduler.RunDue();
                scheduler.RunDue();
            }

            Assert.Empty(store.Current.Values);
        }

        // 공급자들이 주기보다 오래 걸려도 결과가 매번 반영되어야 한다
        [Fact]
        public void SlowProvidersRunOncePerPass()
        {
            var sensors = new[] { new FakeSensor("a"), new FakeSensor("b") };

            foreach (FakeSensor sensor in sensors)
                sensor.OnSample = _ => time.Advance(TimeSpan.FromSeconds(2));

            using Scheduler scheduler = Create(sensors);
            scheduler.SetDisplayed(["a.value", "b.value"], false);
            scheduler.RunDue();

            Assert.All(sensors, s => Assert.Equal(1, s.Calls));
        }

        [Fact]
        public void FailedDeviceProviderDoesNotHideOthers()
        {
            var bad = new FakeDevices("bad")
            {
                OnRead = () => throw new InvalidOperationException()
            };
            using Scheduler scheduler = Create([], [bad, new FakeDevices("good")]);

            scheduler.SetDisplayed([], true);
            scheduler.RunDue();

            Assert.Equal("기기", Assert.Single(store.Current.Devices!).Name);
        }

        [Fact]
        public void AllowedDevicesArePassedToProvidersAndFiltered()
        {
            var devices = new FakeDevices("d") { OnRead = () => [Device("A"), Device("B")] };
            using Scheduler scheduler = Create([], [devices]);
            scheduler.SetDisplayed([], true);
            scheduler.RunDue();
            Assert.Null(devices.Allowed);
            Assert.Equal(2, store.Current.Devices!.Count);

            // 주기를 기다리지 않고 바로 적용된다
            scheduler.SetAllowedDevices(["B"]);
            scheduler.RunDue();
            Assert.Equal(["B"], devices.Allowed!);
            Assert.Equal("B", Assert.Single(store.Current.Devices!).Id);

            // 같은 목록을 다시 정해도 조회하지 않는다
            devices.Allowed = null;
            scheduler.SetAllowedDevices(["B"]);
            scheduler.RunDue();
            Assert.Null(devices.Allowed);

            scheduler.SetAllowedDevices(null);
            scheduler.RunDue();
            Assert.Equal(2, store.Current.Devices!.Count);
        }

        [Fact]
        public void AllowedDevicesChangedWhileRunningAreAppliedNextPass()
        {
            Scheduler? scheduler = null;
            int reads = 0;
            var devices = new FakeDevices("d")
            {
                OnRead = () =>
                {
                    if (reads++ == 0)
                        scheduler!.SetAllowedDevices(["B"]);
                    return [Device("A"), Device("B")];
                }
            };
            scheduler = Create([], [devices]);

            using (scheduler)
            {
                scheduler.SetDisplayed([], true);
                scheduler.RunDue();
                time.Advance(TimeSpan.FromMilliseconds(1));
                scheduler.RunDue();
            }

            Assert.Equal("B", Assert.Single(store.Current.Devices!).Id);
        }

        [Fact]
        public void ChangedIsRaisedOncePerPassAndOnlyOnChange()
        {
            int changes = 0;
            store.Changed += () => changes++;

            var constant = new FakeSensor("a") { OnSample = w => w.Set("a.value", 5) };
            using Scheduler scheduler = Create(
                [constant], [new FakeDevices("d1"), new FakeDevices("d2")]);

            scheduler.SetDisplayed(["a.value"], true);
            scheduler.RunDue();
            Assert.Equal(1, changes);

            IReadOnlyList<WirelessDevice>? devices = store.Current.Devices;
            RunFor(scheduler, 5);

            Assert.Equal(1, changes);
            Assert.Same(devices, store.Current.Devices);
        }

        [Fact]
        public void ListenerErrorDoesNotStopScheduling()
        {
            store.Changed += () => throw new InvalidOperationException();
            var sensor = new FakeSensor("a");
            using Scheduler scheduler = Create([sensor]);

            scheduler.SetDisplayed(["a.value"], false);
            scheduler.RunDue();
            RunFor(scheduler, 1);

            Assert.Equal(2, store.Current.Values["a.value"]);
        }

        [Fact]
        public void RejectsDuplicatedAndUndeclaredMetrics()
        {
            Assert.Throws<ArgumentException>(
                () => Create([new FakeSensor("a"), new FakeSensor("a")]));
            Assert.Throws<ArgumentException>(
                () => new MetricWriter(new HashSet<string>()).Set("x", 1));
        }

        // 실제 스레드로 시작, 반영, 종료가 되는지 확인
        [Fact]
        public void BackgroundThreadPublishesAndStops()
        {
            using var changed = new ManualResetEventSlim();
            store.Changed += changed.Set;
            var sensor = new FakeSensor("a", 0.02);
            var scheduler = new Scheduler(store, [sensor], []);

            scheduler.Start();
            scheduler.SetDisplayed(["a.value"], false);
            Assert.True(changed.Wait(TimeSpan.FromSeconds(10)));

            scheduler.Dispose();
            int calls = sensor.Calls;
            Thread.Sleep(100);
            Assert.Equal(calls, sensor.Calls);
        }
    }
}
