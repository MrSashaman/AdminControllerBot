using System.Text.Json;

public sealed class VoiceTimeService
{
    private readonly string filePath;

    private readonly SemaphoreSlim fileLock =
        new SemaphoreSlim(1, 1);

    private readonly JsonSerializerOptions jsonOptions =
        new JsonSerializerOptions
        {
            WriteIndented = true
        };

    private VoiceTimeDatabase database =
        new VoiceTimeDatabase();

    public VoiceTimeService(string filePath)
    {
        this.filePath = filePath;
    }

    public async Task LoadAsync()
    {
        await fileLock.WaitAsync();

        try
        {
            if (!File.Exists(filePath))
            {
                database = new VoiceTimeDatabase();
                await SaveInternalAsync();
                return;
            }

            string json =
                await File.ReadAllTextAsync(filePath);

            if (string.IsNullOrWhiteSpace(json))
            {
                database = new VoiceTimeDatabase();
                return;
            }

            database =
                JsonSerializer.Deserialize<VoiceTimeDatabase>(
                    json,
                    jsonOptions
                )
                ?? new VoiceTimeDatabase();

            /*
             * Старые активные сессии сбрасываем.
             * Иначе после перезапуска бота может добавиться
             * всё время, пока бот был выключен.
             */
            foreach (VoiceTimeRecord record in database.Users.Values)
            {
                record.SessionStartedAtUtc = null;
            }
        }
        catch (JsonException exception)
        {
            Console.WriteLine(
                $"Ошибка чтения JSON: {exception.Message}"
            );

            database = new VoiceTimeDatabase();
        }
        catch (IOException exception)
        {
            Console.WriteLine(
                $"Ошибка чтения файла: {exception.Message}"
            );

            database = new VoiceTimeDatabase();
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task StartSessionAsync(
        ulong guildId,
        ulong userId,
        string username)
    {
        await fileLock.WaitAsync();

        try
        {
            VoiceTimeRecord record =
                GetOrCreateRecord(
                    guildId,
                    userId,
                    username
                );

            record.Username = username;

            if (record.SessionStartedAtUtc != null)
                return;

            record.SessionStartedAtUtc =
                DateTimeOffset.UtcNow;

            await SaveInternalAsync();
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task<TimeSpan> EndSessionAsync(
        ulong guildId,
        ulong userId,
        string username)
    {
        await fileLock.WaitAsync();

        try
        {
            VoiceTimeRecord record =
                GetOrCreateRecord(
                    guildId,
                    userId,
                    username
                );

            record.Username = username;

            if (record.SessionStartedAtUtc == null)
                return TimeSpan.Zero;

            DateTimeOffset now =
                DateTimeOffset.UtcNow;

            TimeSpan sessionDuration =
                now - record.SessionStartedAtUtc.Value;

            long addedSeconds =
                Math.Max(
                    0,
                    (long)sessionDuration.TotalSeconds
                );

            record.TotalSeconds += addedSeconds;
            record.SessionStartedAtUtc = null;
            record.LastVoiceActivityUtc = now;

            await SaveInternalAsync();

            return TimeSpan.FromSeconds(addedSeconds);
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task<TimeSpan> GetTotalTimeAsync(
        ulong guildId,
        ulong userId)
    {
        await fileLock.WaitAsync();

        try
        {
            string key =
                CreateKey(guildId, userId);

            if (!database.Users.TryGetValue(
                    key,
                    out VoiceTimeRecord? record))
            {
                return TimeSpan.Zero;
            }

            long totalSeconds =
                record.TotalSeconds;

            if (record.SessionStartedAtUtc != null)
            {
                TimeSpan currentSession =
                    DateTimeOffset.UtcNow -
                    record.SessionStartedAtUtc.Value;

                totalSeconds += Math.Max(
                    0,
                    (long)currentSession.TotalSeconds
                );
            }

            return TimeSpan.FromSeconds(totalSeconds);
        }
        finally
        {
            fileLock.Release();
        }
    }

    public async Task<List<VoiceTimeResult>>
        GetGuildStatisticsAsync(ulong guildId)
    {
        await fileLock.WaitAsync();

        try
        {
            DateTimeOffset now =
                DateTimeOffset.UtcNow;

            return database.Users.Values
                .Where(record =>
                    record.GuildId == guildId)
                .Select(record =>
                {
                    long seconds =
                        record.TotalSeconds;

                    if (record.SessionStartedAtUtc != null)
                    {
                        seconds += Math.Max(
                            0,
                            (long)(
                                now -
                                record.SessionStartedAtUtc.Value
                            ).TotalSeconds
                        );
                    }

                    return new VoiceTimeResult
                    {
                        UserId = record.UserId,
                        Username = record.Username,
                        TotalTime =
                            TimeSpan.FromSeconds(seconds)
                    };
                })
                .ToList();
        }
        finally
        {
            fileLock.Release();
        }
    }

    public bool IsSessionActive(
        ulong guildId,
        ulong userId)
    {
        string key =
            CreateKey(guildId, userId);

        return database.Users.TryGetValue(
                   key,
                   out VoiceTimeRecord? record
               )
               && record.SessionStartedAtUtc != null;
    }

    private VoiceTimeRecord GetOrCreateRecord(
        ulong guildId,
        ulong userId,
        string username)
    {
        string key =
            CreateKey(guildId, userId);

        if (database.Users.TryGetValue(
                key,
                out VoiceTimeRecord? existingRecord))
        {
            return existingRecord;
        }

        var newRecord = new VoiceTimeRecord
        {
            GuildId = guildId,
            UserId = userId,
            Username = username
        };

        database.Users[key] = newRecord;

        return newRecord;
    }

    private async Task SaveInternalAsync()
    {
        string json =
            JsonSerializer.Serialize(
                database,
                jsonOptions
            );

        string? directory =
            Path.GetDirectoryName(
                Path.GetFullPath(filePath)
            );

        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        string temporaryFile =
            filePath + ".tmp";

        await File.WriteAllTextAsync(
            temporaryFile,
            json
        );

        File.Move(
            temporaryFile,
            filePath,
            true
        );
    }

    private static string CreateKey(
        ulong guildId,
        ulong userId)
    {
        return $"{guildId}:{userId}";
    }
}

public sealed class VoiceTimeDatabase
{
    public Dictionary<string, VoiceTimeRecord> Users { get; set; }
        = new Dictionary<string, VoiceTimeRecord>();
}

public sealed class VoiceTimeRecord
{
    public ulong GuildId { get; set; }

    public ulong UserId { get; set; }

    public string Username { get; set; }
        = "Unknown";

    public long TotalSeconds { get; set; }

    public DateTimeOffset? SessionStartedAtUtc { get; set; }

    public DateTimeOffset? LastVoiceActivityUtc { get; set; }
}

public sealed class VoiceTimeResult
{
    public ulong UserId { get; set; }

    public string Username { get; set; }
        = "Unknown";

    public TimeSpan TotalTime { get; set; }
}