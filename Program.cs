using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Discord;
using Discord.WebSocket;

namespace ADMINCONTROLLERBOT
{
    internal class Program
    {
        private const string Token = "YourToken";

        private const string AdminModeRoleName = "🔨";

        private const string StaffRoleName = "Администрация Сервера";

        private DiscordSocketClient client = null!;
        private VoiceTimeService voiceTimeService = null!;

        private static void Main(string[] args)
        {
            new Program()
                .MainAsync()
                .GetAwaiter()
                .GetResult();
        }

        private async Task MainAsync()
        {
            var config = new DiscordSocketConfig
            {
                GatewayIntents =
                    GatewayIntents.Guilds |
                    GatewayIntents.GuildMembers |
                    GatewayIntents.GuildMessages |
                    GatewayIntents.DirectMessages |
                    GatewayIntents.MessageContent |
                    GatewayIntents.GuildVoiceStates,

                LogLevel = LogSeverity.Info
            };

            client = new DiscordSocketClient(config);
            voiceTimeService = new VoiceTimeService("voice-time.json");

            client.Log += LogAsync;
            client.Ready += ReadyAsync;
            client.MessageReceived += CommandsHandlerAsync;
            client.UserVoiceStateUpdated += UserVoiceStateUpdatedAsync;

            await voiceTimeService.LoadAsync();

            await client.LoginAsync(TokenType.Bot, Token);
            await client.StartAsync();

            await Task.Delay(Timeout.Infinite);
        }

        private Task LogAsync(LogMessage message)
        {
            Console.WriteLine(message);
            return Task.CompletedTask;
        }

        private async Task ReadyAsync()
        {
            Console.WriteLine(
                $"Бот запущен: {client.CurrentUser.Username}"
            );


            foreach (SocketGuild guild in client.Guilds)
            {
                foreach (SocketVoiceChannel voiceChannel in guild.VoiceChannels)
                {
                    foreach (SocketGuildUser user in voiceChannel.ConnectedUsers)
                    {
                        if (!HasAdminMode(user))
                            continue;

                        await voiceTimeService.StartSessionAsync(
                            guild.Id,
                            user.Id,
                            user.Username
                        );

                        Console.WriteLine(
                            $"Восстановлен учёт Admin Mode: " +
                            $"{user.Username}, канал {voiceChannel.Name}"
                        );
                    }
                }
            }
        }

        private async Task CommandsHandlerAsync(SocketMessage message)
        {
            if (message.Author.IsBot)
                return;

            if (message is not SocketUserMessage userMessage)
                return;

            string[] arguments = userMessage.Content
                .Trim()
                .Split(
                    ' ',
                    StringSplitOptions.RemoveEmptyEntries
                );

            if (arguments.Length == 0)
                return;

            string command = arguments[0].ToLowerInvariant();

            switch (command)
            {
                case "!привет":
                {
                    await message.Channel.SendMessageAsync(
                        $"Привет, {message.Author.Mention}!"
                    );

                    break;
                }

                case "!тест":
                {
                    await message.Channel.SendMessageAsync(
                        "Бот работает."
                    );

                    break;
                }

                case "!adminmode":
                case "!ам":
                {
                    await ToggleAdminModeAsync(userMessage);
                    break;
                }

                case "!admintime":
                case "!админвремя":
                {
                    await ShowAdminTimeAsync(userMessage);
                    break;
                }

                case "!adminstats":
                case "!админстатистика":
                {
                    await ShowAllAdminStatisticsAsync(userMessage);
                    break;
                }
            }
        }

        private async Task ToggleAdminModeAsync(
            SocketUserMessage message)
        {
            if (message.Channel is not SocketGuildChannel guildChannel)
            {
                await message.Channel.SendMessageAsync(
                    "❌ Admin Mode можно использовать только на сервере."
                );

                return;
            }

            if (message.Author is not SocketGuildUser guildUser)
            {
                await message.Channel.SendMessageAsync(
                    "❌ Не удалось получить участника сервера."
                );

                return;
            }


            if (!CanUseAdminMode(guildUser))
            {
                await message.Channel.SendMessageAsync(
                    $"❌ У тебя нет роли `{StaffRoleName}`, " +
                    $"необходимой для использования Admin Mode."
                );

                return;
            }

            SocketRole? adminModeRole =
                guildChannel.Guild.Roles.FirstOrDefault(
                    role => string.Equals(
                        role.Name,
                        AdminModeRoleName,
                        StringComparison.OrdinalIgnoreCase
                    )
                );

            if (adminModeRole == null)
            {
                await message.Channel.SendMessageAsync(
                    $"❌ Роль `{AdminModeRoleName}` не найдена."
                );

                return;
            }

            try
            {
                if (HasAdminMode(guildUser))
                {
                    await DisableAdminModeAsync(
                        message,
                        guildUser,
                        adminModeRole
                    );
                }
                else
                {
                    await EnableAdminModeAsync(
                        message,
                        guildUser,
                        adminModeRole
                    );
                }
            }
            catch (Discord.Net.HttpException exception)
            {
                Console.WriteLine(exception);

                await message.Channel.SendMessageAsync(
                    "❌ Discord не разрешил изменить роль.\n" +
                    "Проверь право `Управление ролями` и расположение " +
                    "роли бота в иерархии."
                );
            }
            catch (Exception exception)
            {
                Console.WriteLine(exception);

                await message.Channel.SendMessageAsync(
                    $"❌ Ошибка Admin Mode: `{exception.Message}`"
                );
            }
        }

        private async Task EnableAdminModeAsync(
            SocketUserMessage message,
            SocketGuildUser guildUser,
            SocketRole adminModeRole)
        {

            await guildUser.AddRoleAsync(adminModeRole);

            bool startedVoiceSession = false;


            if (guildUser.VoiceChannel != null)
            {
                await voiceTimeService.StartSessionAsync(
                    guildUser.Guild.Id,
                    guildUser.Id,
                    guildUser.Username
                );

                startedVoiceSession = true;
            }

            Console.WriteLine(
                $"Admin Mode включён для {guildUser.Username}."
            );

            string voiceStatus = startedVoiceSession
                ? $"\n🎙️ Учёт времени начат в канале " +
                  $"**{guildUser.VoiceChannel!.Name}**."
                : "\n🎙️ Учёт начнётся после входа в голосовой канал.";

            await message.Channel.SendMessageAsync(
                $"🔨 **Admin Mode включён** для {guildUser.Mention}." +
                voiceStatus
            );
        }

        private async Task DisableAdminModeAsync(
            SocketUserMessage message,
            SocketGuildUser guildUser,
            SocketRole adminModeRole)
        {
            TimeSpan sessionTime = TimeSpan.Zero;
            bool hadActiveSession =
                voiceTimeService.IsSessionActive(
                    guildUser.Guild.Id,
                    guildUser.Id
                );


            if (hadActiveSession)
            {
                sessionTime =
                    await voiceTimeService.EndSessionAsync(
                        guildUser.Guild.Id,
                        guildUser.Id,
                        guildUser.Username
                    );
            }

            await guildUser.RemoveRoleAsync(adminModeRole);

            Console.WriteLine(
                $"Admin Mode выключен для {guildUser.Username}. " +
                $"Сессия: {FormatTime(sessionTime)}"
            );

            string sessionMessage = hadActiveSession
                ? $"\n⏱️ Время текущей сессии: " +
                  $"**{FormatTime(sessionTime)}**."
                : "\n⏱️ Активной голосовой сессии не было.";

            await message.Channel.SendMessageAsync(
                $"🌲 **Admin Mode выключен** для {guildUser.Mention}." +
                sessionMessage
            );
        }

        private async Task UserVoiceStateUpdatedAsync(
            SocketUser socketUser,
            SocketVoiceState oldState,
            SocketVoiceState newState)
        {
            if (socketUser.IsBot)
                return;

            if (socketUser is not SocketGuildUser guildUser)
                return;


            if (!HasAdminMode(guildUser))
                return;

            bool wasInVoice = oldState.VoiceChannel != null;
            bool isInVoice = newState.VoiceChannel != null;

            if (!wasInVoice && isInVoice)
            {
                await voiceTimeService.StartSessionAsync(
                    guildUser.Guild.Id,
                    guildUser.Id,
                    guildUser.Username
                );

                Console.WriteLine(
                    $"{guildUser.Username} начал административную " +
                    $"голосовую сессию в {newState.VoiceChannel!.Name}."
                );

                return;
            }

            if (wasInVoice && !isInVoice)
            {
                TimeSpan sessionTime =
                    await voiceTimeService.EndSessionAsync(
                        guildUser.Guild.Id,
                        guildUser.Id,
                        guildUser.Username
                    );

                Console.WriteLine(
                    $"{guildUser.Username} завершил административную " +
                    $"голосовую сессию. Время: {FormatTime(sessionTime)}"
                );

                return;
            }


            if (wasInVoice &&
                isInVoice &&
                oldState.VoiceChannel!.Id != newState.VoiceChannel!.Id)
            {
                Console.WriteLine(
                    $"{guildUser.Username} перешёл из " +
                    $"{oldState.VoiceChannel.Name} в " +
                    $"{newState.VoiceChannel.Name}. " +
                    "Учёт времени продолжается."
                );
            }
        }

        private async Task ShowAdminTimeAsync(
            SocketUserMessage message)
        {
            if (message.Channel is not SocketGuildChannel guildChannel)
            {
                await message.Channel.SendMessageAsync(
                    "❌ Эту команду можно использовать только на сервере."
                );

                return;
            }

            SocketGuildUser? targetUser = null;

            if (message.MentionedUsers.Count > 0)
            {
                ulong targetId = message.MentionedUsers.First().Id;

                targetUser =
                    guildChannel.Guild.GetUser(targetId);
            }

            targetUser ??=
                message.Author as SocketGuildUser;

            if (targetUser == null)
            {
                await message.Channel.SendMessageAsync(
                    "❌ Не удалось найти пользователя."
                );

                return;
            }

            TimeSpan totalTime =
                await voiceTimeService.GetTotalTimeAsync(
                    guildChannel.Guild.Id,
                    targetUser.Id
                );

            bool sessionActive =
                voiceTimeService.IsSessionActive(
                    guildChannel.Guild.Id,
                    targetUser.Id
                );

            bool adminModeActive =
                HasAdminMode(targetUser);

            string adminModeStatus = adminModeActive
                ? "🟢 Admin Mode включён"
                : "⚫ Admin Mode выключен";

            string voiceStatus = sessionActive
                ? "\n🎙️ Сейчас идёт учёт голосового времени."
                : string.Empty;

            await message.Channel.SendMessageAsync(
                $"📊 **Статистика {targetUser.Mention}**\n" +
                $"{adminModeStatus}\n" +
                $"Общее время: **{FormatTime(totalTime)}**" +
                voiceStatus
            );
        }

        private async Task ShowAllAdminStatisticsAsync(
            SocketUserMessage message)
        {
            if (message.Channel is not SocketGuildChannel guildChannel)
            {
                await message.Channel.SendMessageAsync(
                    "❌ Эту команду можно использовать только на сервере."
                );

                return;
            }

            if (message.Author is not SocketGuildUser commandAuthor)
            {
                return;
            }

            if (!CanUseAdminMode(commandAuthor))
            {
                await message.Channel.SendMessageAsync(
                    "❌ Эта команда доступна только администрации."
                );

                return;
            }

            List<VoiceTimeResult> statistics =
                await voiceTimeService.GetGuildStatisticsAsync(
                    guildChannel.Guild.Id
                );

            if (statistics.Count == 0)
            {
                await message.Channel.SendMessageAsync(
                    "Статистика голосовой активности пока пуста."
                );

                return;
            }

            IEnumerable<string> lines = statistics
                .OrderByDescending(result => result.TotalTime)
                .Select((result, index) =>
                {
                    SocketGuildUser? user =
                        guildChannel.Guild.GetUser(result.UserId);

                    string activeMark =
                        user != null && HasAdminMode(user)
                            ? " 🟢"
                            : string.Empty;

                    return
                        $"{index + 1}. **{result.Username}** — " +
                        $"{FormatTime(result.TotalTime)}{activeMark}";
                });

            string response =
                "🎙️ **Голосовая активность администрации**\n\n" +
                string.Join("\n", lines);

            if (response.Length > 1900)
            {
                response =
                    response[..1900] +
                    "\n...";
            }

            await message.Channel.SendMessageAsync(response);
        }

        private static bool HasAdminMode(SocketGuildUser user)
        {
            return user.Roles.Any(
                role => string.Equals(
                    role.Name,
                    AdminModeRoleName,
                    StringComparison.OrdinalIgnoreCase
                )
            );
        }

        private static bool CanUseAdminMode(SocketGuildUser user)
        {

            if (user.Guild.OwnerId == user.Id)
                return true;


            return user.Roles.Any(
                role => string.Equals(
                    role.Name,
                    StaffRoleName,
                    StringComparison.OrdinalIgnoreCase
                )
            );
        }

        private static string FormatTime(TimeSpan time)
        {
            int totalHours = (int)time.TotalHours;

            return
                $"{totalHours:D2} ч. " +
                $"{time.Minutes:D2} мин. " +
                $"{time.Seconds:D2} сек.";
        }
    }
}