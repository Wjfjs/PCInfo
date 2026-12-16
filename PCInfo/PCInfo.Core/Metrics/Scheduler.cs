using PCInfo.Core.Logging;

namespace PCInfo.Core.Metrics
{
    // 표시 중인 항목의 공급자만, 각자의 주기로 실행해 MetricStore에 넣는다.
    // 모든 공급자를 스레드 하나에서 차례로 실행해 깨어나는 횟수를 줄인다.
    public sealed class Scheduler : IDisposable
    {
        private static readonly TimeSpan MaxRetryInterval = TimeSpan.FromMinutes(5);

        private readonly MetricStore store;
        private readonly TimeProvider time;
        private readonly long startTimestamp;
        private readonly List<Job> jobs = new();

        // 아래 필드와 Job의 상태를 보호한다. 공급자는 잠금 밖에서 호출한다.
        private readonly object gate = new();
        private readonly AutoResetEvent wake = new(false);

        private Thread? thread;
        private IReadOnlySet<string>? allowedDeviceIds;
        private bool paused;
        private bool stopping;

        public Scheduler(
            MetricStore store,
            IEnumerable<ISensorProvider> sensors,
            IEnumerable<IDeviceProvider> devices,
            TimeProvider? time = null)
        {
            this.store = store;
            this.time = time ?? TimeProvider.System;
            startTimestamp = this.time.GetTimestamp();

            foreach (ISensorProvider sensor in sensors)
                jobs.Add(new SensorJob(sensor));

            foreach (IDeviceProvider device in devices)
                jobs.Add(new DeviceJob(device));

            Metrics = jobs.OfType<SensorJob>()
                .SelectMany(j => j.Provider.Metrics).ToList();

            ThrowIfDuplicated(jobs.Select(j => j.Id), "공급자");
            ThrowIfDuplicated(Metrics.Select(m => m.Id), "항목");
        }

        // 등록된 공급자가 제공하는 모든 항목
        public IReadOnlyList<MetricDescriptor> Metrics { get; }

        public void Start()
        {
            lock (gate)
            {
                if (thread != null || stopping)
                    return;

                thread = new Thread(Loop)
                {
                    IsBackground = true,
                    Name = "PCInfo.Scheduler"
                };
                thread.Start();
            }
        }

        // 화면에 표시하는 항목을 알린다. 나머지 공급자는 실행하지 않는다.
        public void SetDisplayed(IEnumerable<string> metricIds, bool showDevices)
        {
            var displayed = new HashSet<string>(metricIds);

            lock (gate)
            {
                foreach (Job job in jobs)
                {
                    bool active = job is SensorJob sensor
                        ? sensor.Ids.Overlaps(displayed)
                        : showDevices;

                    if (active == job.Active)
                        continue;

                    job.Active = active;
                    job.Failures = 0;
                    job.Due = TimeSpan.Zero;
                    job.NeedsClear = !active;
                }
            }

            wake.Set();
        }

        // 표시할 기기를 고른다. null이면 감지된 모든 기기
        public void SetAllowedDevices(IEnumerable<string>? deviceIds)
        {
            HashSet<string>? next = deviceIds?.ToHashSet();

            lock (gate)
            {
                // 같은 목록이면 다시 조회할 필요가 없다
                if (next == null
                    ? allowedDeviceIds == null
                    : allowedDeviceIds?.SetEquals(next) == true)
                    return;

                allowedDeviceIds = next;

                foreach (Job job in jobs.OfType<DeviceJob>())
                    job.Due = TimeSpan.Zero;
            }

            wake.Set();
        }

        // 화면 잠금, 절전, 최소화처럼 아무도 보지 않는 동안 멈춘다
        public void SetPaused(bool value)
        {
            lock (gate)
            {
                if (paused == value)
                    return;

                paused = value;

                if (!value)
                    MarkAllDue();
            }

            wake.Set();
        }

        // 주기를 기다리지 않고 모두 한 번 읽는다
        public void RequestRefresh()
        {
            lock (gate)
                MarkAllDue();

            wake.Set();
        }

        public void Dispose()
        {
            Thread? running;

            lock (gate)
            {
                if (stopping)
                    return;

                stopping = true;
                running = thread;
            }

            wake.Set();

            // 공급자가 응답하지 않아도 프로그램 종료를 막지 않는다
            running?.Join(TimeSpan.FromSeconds(2));
        }

        private void Loop()
        {
            while (true)
            {
                TimeSpan? wait = RunDue();

                lock (gate)
                {
                    if (stopping)
                        return;
                }

                // 실행할 것이 없으면 깨울 때까지 완전히 멈춘다.
                // 1ms 미만은 버려지므로 올림해 일찍 깨어나지 않게 한다.
                wake.WaitOne(wait is { } time
                    ? (int)Math.Ceiling(time.TotalMilliseconds)
                    : Timeout.Infinite);
            }
        }

        // 때가 된 작업을 모두 실행하고, 다음 작업까지 남은 시간을 돌려준다.
        // 기다릴 작업이 없으면 null
        internal TimeSpan? RunDue()
        {
            var update = new StoreUpdate();

            // 시작 시각을 고정해, 느린 공급자가 있어도 한 번에 하나씩만 실행하고
            // 결과를 반영하게 한다
            TimeSpan passStart = Now;

            // 한 번 도는 동안은 같은 목록을 써서 조회와 걸러내기가 어긋나지 않게 한다
            IReadOnlySet<string>? allowed;

            lock (gate)
                allowed = allowedDeviceIds;

            update.AllowedDeviceIds = allowed;

            while (NextDueJob(update, passStart) is { } job)
            {
                Exception? error = null;

                try
                {
                    job.Run(allowed);
                }
                catch (Exception ex)
                {
                    error = ex;
                }

                Complete(job, error, update, passStart);
            }

            try
            {
                store.Apply(update);
            }
            catch (Exception ex)
            {
                // 변경 알림을 받는 쪽의 오류로 조회가 멈추지 않게 한다
                Log.Error("변경 알림을 처리하지 못했습니다.", ex);
            }

            lock (gate)
            {
                if (paused || !jobs.Any(j => j.Active))
                    return null;

                TimeSpan wait = jobs.Where(j => j.Active).Min(j => j.Due) - Now;
                return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
            }
        }

        private TimeSpan Now => time.GetElapsedTime(startTimestamp);

        private Job? NextDueJob(StoreUpdate update, TimeSpan now)
        {
            lock (gate)
            {
                foreach (Job job in jobs.Where(j => j.NeedsClear))
                {
                    job.NeedsClear = false;
                    job.Clear(update);
                }

                if (paused || stopping)
                    return null;

                return jobs.FirstOrDefault(j => j.Active && j.Due <= now);
            }
        }

        private void Complete(
            Job job, Exception? error, StoreUpdate update, TimeSpan passStart)
        {
            lock (gate)
            {
                job.Failures = error == null ? 0 : job.Failures + 1;

                // 실행하는 동안 고른 기기가 바뀌었으면 바로 다시 조회한다
                job.Due = job is DeviceJob &&
                    !ReferenceEquals(update.AllowedDeviceIds, allowedDeviceIds)
                        ? passStart + TimeSpan.FromTicks(1)
                        : NextDue(job);

                // 실행하는 동안 화면에서 빠졌으면 결과를 버린다
                if (job.Active && error == null)
                    job.Publish(update);
                else if (job.Active)
                    job.PublishFailure(update);
            }

            if (error != null && job.Failures == 1)
                Log.Error($"{job.Id}을(를) 조회하지 못했습니다.", error);
        }

        private TimeSpan NextDue(Job job)
        {
            TimeSpan interval = job.Interval;

            // 연속으로 실패하면 간격을 두 배씩 늘린다
            for (int i = 0; i < job.Failures && interval < MaxRetryInterval; i++)
                interval *= 2;

            if (job.Failures > 0 && interval > MaxRetryInterval)
                interval = MaxRetryInterval > job.Interval
                    ? MaxRetryInterval : job.Interval;

            // 주기의 배수에 맞춰 여러 공급자가 함께 실행되게 한다
            long periods = Now.Ticks / interval.Ticks + 1;
            return TimeSpan.FromTicks(periods * interval.Ticks);
        }

        private void MarkAllDue()
        {
            foreach (Job job in jobs)
                job.Due = TimeSpan.Zero;
        }

        private static void ThrowIfDuplicated(IEnumerable<string> ids, string kind)
        {
            string? duplicate = ids.GroupBy(id => id)
                .FirstOrDefault(g => g.Count() > 1)?.Key;

            if (duplicate != null)
                throw new ArgumentException($"{kind} ID가 중복되었습니다: {duplicate}");
        }

        private abstract class Job
        {
            public abstract string Id { get; }
            public abstract TimeSpan Interval { get; }

            public bool Active { get; set; }
            public bool NeedsClear { get; set; }
            public int Failures { get; set; }
            public TimeSpan Due { get; set; }

            public abstract void Run(IReadOnlySet<string>? allowedDeviceIds);
            public abstract void Publish(StoreUpdate update);
            public abstract void PublishFailure(StoreUpdate update);

            // 더 이상 표시하지 않는 값을 지운다
            public abstract void Clear(StoreUpdate update);
        }

        private sealed class SensorJob(ISensorProvider provider) : Job
        {
            private MetricWriter? result;

            public ISensorProvider Provider => provider;
            public HashSet<string> Ids { get; } =
                provider.Metrics.Select(m => m.Id).ToHashSet();

            public override string Id => provider.Id;
            public override TimeSpan Interval => provider.DefaultInterval;

            public override void Run(IReadOnlySet<string>? allowedDeviceIds)
            {
                result = new MetricWriter(Ids);
                provider.Sample(result);
            }

            public override void Publish(StoreUpdate update)
            {
                foreach ((string id, double? value) in result!.Values)
                    update.Metrics[id] = value;
            }

            public override void PublishFailure(StoreUpdate update)
            {
                foreach (string id in Ids)
                    update.Metrics[id] = null;
            }

            public override void Clear(StoreUpdate update)
            {
                foreach (string id in Ids)
                {
                    update.Metrics.Remove(id);
                    update.RemovedMetrics.Add(id);
                }
            }
        }

        private sealed class DeviceJob(IDeviceProvider provider) : Job
        {
            private IReadOnlyList<WirelessDevice> result = [];

            public override string Id => provider.Id;
            public override TimeSpan Interval => provider.DefaultInterval;

            public override void Run(IReadOnlySet<string>? allowedDeviceIds) =>
                result = provider.Read(allowedDeviceIds);

            public override void Publish(StoreUpdate update)
            {
                update.ClearDevices = false;
                update.Devices[Id] = result;
            }

            public override void PublishFailure(StoreUpdate update) =>
                update.Devices[Id] = null;

            // 기기 공급자는 항상 함께 켜지고 꺼진다
            public override void Clear(StoreUpdate update)
            {
                update.Devices.Clear();
                update.ClearDevices = true;
            }
        }
    }
}
