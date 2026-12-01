using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace wifiwatchdog.configuration
{
    /// <summary>
    /// 负责 WiFiWatchdog 配置文件的查找、JSON 反序列化解析、参数合法性校验及安全回退。
    /// </summary>
    public sealed class WatchdogConfigLoader
    {
        private const string kConfigFolderName = "Config";
        private const string kConfigFileName = "appsettings.json";

        /// <summary>
        /// 根据可选显式路径或默认约定路径查找并加载配置。
        /// </summary>
        /// <param name="explicitPath">命令行显式指定的配置文件路径；为空时自动查找默认位置。</param>
        /// <param name="baseDirectory">程序基准目录；为空时使用 <see cref="AppDomain.CurrentDomain"/> 的基目录。</param>
        /// <returns>包含生效配置与校验详情的加载结果。</returns>
        public ConfigValidationResult Load(string explicitPath = null, string baseDirectory = null)
        {
            string resolvedBaseDir = string.IsNullOrWhiteSpace(baseDirectory)
                ? AppDomain.CurrentDomain.BaseDirectory
                : baseDirectory;

            string configPath = ResolveConfigFilePath(explicitPath, resolvedBaseDir);
            List<string> warnings = new List<string>();
            List<string> errors = new List<string>();

            if (string.IsNullOrWhiteSpace(configPath) || !File.Exists(configPath))
            {
                WatchdogConfig defaultConfig = new WatchdogConfig();
                if (!string.IsNullOrWhiteSpace(explicitPath))
                {
                    errors.Add("指定的配置文件不存在: " + configPath + "，已回退为安全默认配置。");
                }
                else
                {
                    warnings.Add("未找到配置文件，已使用默认配置运行并停用未明确目标的自动重连。");
                }

                ConfigValidationResult fallbackValidated = Validate(defaultConfig);
                warnings.AddRange(fallbackValidated.Warnings);
                errors.AddRange(fallbackValidated.Errors);
                return new ConfigValidationResult(fallbackValidated.Config, configPath, false, warnings, errors);
            }

            try
            {
                string jsonContent = File.ReadAllText(configPath, Encoding.UTF8);
                return LoadFromJson(jsonContent, configPath);
            }
            catch (Exception ex)
            {
                errors.Add("读取配置文件失败 (" + configPath + "): " + ex.Message + "，已使用安全默认配置。");
                WatchdogConfig safeConfig = new WatchdogConfig
                {
                    AutoConnectEnabled = false
                };
                ConfigValidationResult validated = Validate(safeConfig);
                warnings.AddRange(validated.Warnings);
                errors.AddRange(validated.Errors);
                return new ConfigValidationResult(validated.Config, configPath, false, warnings, errors);
            }
        }

        /// <summary>
        /// 从 JSON 字符串解析配置并执行完整参数校验。
        /// </summary>
        /// <param name="jsonContent">JSON 配置文本。</param>
        /// <param name="sourcePath">配置来源路径标识，仅用于提示信息。</param>
        /// <returns>配置校验结果。</returns>
        public ConfigValidationResult LoadFromJson(string jsonContent, string sourcePath = "")
        {
            List<string> warnings = new List<string>();
            List<string> errors = new List<string>();

            if (string.IsNullOrWhiteSpace(jsonContent))
            {
                errors.Add("配置文件内容为空，已使用默认配置并停用自动重连以策安全。");
                WatchdogConfig safeEmptyConfig = new WatchdogConfig
                {
                    AutoConnectEnabled = false
                };
                ConfigValidationResult emptyValidated = Validate(safeEmptyConfig);
                warnings.AddRange(emptyValidated.Warnings);
                errors.AddRange(emptyValidated.Errors);
                return new ConfigValidationResult(emptyValidated.Config, sourcePath, false, warnings, errors);
            }

            try
            {
                JavaScriptSerializer serializer = new JavaScriptSerializer();
                Dictionary<string, object> rawMap = serializer.Deserialize<Dictionary<string, object>>(jsonContent);
                if (rawMap == null)
                {
                    errors.Add("配置文件根对象无效，已使用安全默认配置。");
                    WatchdogConfig safeNullConfig = new WatchdogConfig
                    {
                        AutoConnectEnabled = false
                    };
                    ConfigValidationResult nullValidated = Validate(safeNullConfig);
                    return new ConfigValidationResult(nullValidated.Config, sourcePath, false, warnings, errors);
                }

                // 构建大小写不敏感字典以增强手工编辑配置文件的容错性。
                Dictionary<string, object> map = new Dictionary<string, object>(rawMap, StringComparer.OrdinalIgnoreCase);
                WatchdogConfig parsed = MapDictionaryToConfig(map, warnings, errors);
                ConfigValidationResult validated = Validate(parsed);
                warnings.AddRange(validated.Warnings);
                errors.AddRange(validated.Errors);

                return new ConfigValidationResult(validated.Config, sourcePath, true, warnings, errors);
            }
            catch (Exception ex)
            {
                errors.Add("解析 JSON 配置文件失败: " + ex.Message + "，已回退安全默认配置并停用自动重连。");
                WatchdogConfig safeErrorConfig = new WatchdogConfig
                {
                    AutoConnectEnabled = false
                };
                ConfigValidationResult errorValidated = Validate(safeErrorConfig);
                warnings.AddRange(errorValidated.Warnings);
                errors.AddRange(errorValidated.Errors);
                return new ConfigValidationResult(errorValidated.Config, sourcePath, false, warnings, errors);
            }
        }

        /// <summary>
        /// 对配置对象执行范围检查和业务安全校验，并将越界参数安全回退为默认值。
        /// </summary>
        /// <param name="rawConfig">待校验的配置对象。</param>
        /// <returns>包含修正后配置及警告/错误列表的校验结果。</returns>
        public ConfigValidationResult Validate(WatchdogConfig rawConfig)
        {
            WatchdogConfig config = rawConfig != null ? rawConfig.Clone() : new WatchdogConfig();
            List<string> warnings = new List<string>();
            List<string> errors = new List<string>();

            config.InterfaceName = config.InterfaceName.Trim();
            config.TargetSSID = config.TargetSSID.Trim();
            config.LogDirectory = config.LogDirectory.Trim();

            config.CheckIntervalSeconds = ValidateIntRange(
                config.CheckIntervalSeconds,
                1,
                3600,
                WatchdogConfig.kDefaultCheckIntervalSeconds,
                "CheckIntervalSeconds",
                errors);

            config.ConfirmDisconnectSeconds = ValidateIntRange(
                config.ConfirmDisconnectSeconds,
                0,
                300,
                WatchdogConfig.kDefaultConfirmDisconnectSeconds,
                "ConfirmDisconnectSeconds",
                errors);

            config.ConnectTimeoutSeconds = ValidateIntRange(
                config.ConnectTimeoutSeconds,
                3,
                180,
                WatchdogConfig.kDefaultConnectTimeoutSeconds,
                "ConnectTimeoutSeconds",
                errors);

            config.ConsecutiveFailureAlertThreshold = ValidateIntRange(
                config.ConsecutiveFailureAlertThreshold,
                1,
                1000,
                WatchdogConfig.kDefaultConsecutiveFailureAlertThreshold,
                "ConsecutiveFailureAlertThreshold",
                errors);

            config.RecoveryStabilizationSeconds = ValidateIntRange(
                config.RecoveryStabilizationSeconds,
                0,
                300,
                WatchdogConfig.kDefaultRecoveryStabilizationSeconds,
                "RecoveryStabilizationSeconds",
                errors);

            config.GatewayCheckIntervalSeconds = ValidateIntRange(
                config.GatewayCheckIntervalSeconds,
                1,
                3600,
                WatchdogConfig.kDefaultGatewayCheckIntervalSeconds,
                "GatewayCheckIntervalSeconds",
                errors);

            config.PingTimeoutMs = ValidateIntRange(
                config.PingTimeoutMs,
                200,
                30000,
                WatchdogConfig.kDefaultPingTimeoutMs,
                "PingTimeoutMs",
                errors);

            config.ExternalCheckIntervalSeconds = ValidateIntRange(
                config.ExternalCheckIntervalSeconds,
                5,
                86400,
                WatchdogConfig.kDefaultExternalCheckIntervalSeconds,
                "ExternalCheckIntervalSeconds",
                errors);

            config.ExternalCheckTimeoutMs = ValidateIntRange(
                config.ExternalCheckTimeoutMs,
                200,
                30000,
                WatchdogConfig.kDefaultExternalCheckTimeoutMs,
                "ExternalCheckTimeoutMs",
                errors);

            config.LogRetentionDays = ValidateIntRange(
                config.LogRetentionDays,
                1,
                3650,
                WatchdogConfig.kDefaultLogRetentionDays,
                "LogRetentionDays",
                errors);

            // 校验重试间隔序列。
            List<int> validIntervals = new List<int>();
            if (config.RetryIntervalsSeconds != null)
            {
                foreach (int interval in config.RetryIntervalsSeconds)
                {
                    if (interval >= 1 && interval <= 3600)
                    {
                        validIntervals.Add(interval);
                    }
                    else
                    {
                        errors.Add("RetryIntervalsSeconds 包含无效间隔值 " + interval + "（有效范围 1-3600 秒），已忽略该项。");
                    }
                }
            }

            if (validIntervals.Count == 0)
            {
                errors.Add("RetryIntervalsSeconds 为空或全无效，已回退默认序列 [5, 10, 20, 30]。");
                validIntervals = WatchdogConfig.CreateDefaultRetryIntervals();
            }

            config.RetryIntervalsSeconds = validIntervals;

            // 校验日志目录。
            if (string.IsNullOrWhiteSpace(config.LogDirectory))
            {
                errors.Add("LogDirectory 不能为空，已回退默认值 \"" + WatchdogConfig.kDefaultLogDirectory + "\"。");
                config.LogDirectory = WatchdogConfig.kDefaultLogDirectory;
            }

            // 校验外网探测目标列表。
            List<string> validTargets = new List<string>();
            if (config.ExternalCheckTargets != null)
            {
                foreach (string target in config.ExternalCheckTargets)
                {
                    if (!string.IsNullOrWhiteSpace(target))
                    {
                        validTargets.Add(target.Trim());
                    }
                }
            }

            if (config.ExternalCheckEnabled && validTargets.Count == 0)
            {
                warnings.Add("已启用 ExternalCheckEnabled 但未配置有效目标，已回退默认目标 [223.5.5.5, 8.8.8.8]。");
                validTargets = WatchdogConfig.CreateDefaultExternalTargets();
            }

            config.ExternalCheckTargets = validTargets;

            // 校验自动重连目标策略。
            if (config.AutoConnectEnabled && string.IsNullOrEmpty(config.TargetSSID) && !config.AllowAnySavedProfile)
            {
                warnings.Add("AutoConnectEnabled 为 true，但未配置 TargetSSID 且 AllowAnySavedProfile 为 false。监控将正常运行，但在明确目标前不会触发自动重连。");
            }

            if (config.SwitchToTargetIfConnectedOther && string.IsNullOrEmpty(config.TargetSSID))
            {
                warnings.Add("SwitchToTargetIfConnectedOther 为 true 但 TargetSSID 为空，强制切换策略将被忽略。");
                config.SwitchToTargetIfConnectedOther = false;
            }

            return new ConfigValidationResult(config, string.Empty, true, warnings, errors);
        }

        /// <summary>
        /// 解析配置文件最终路径。
        /// </summary>
        /// <param name="explicitPath">用户显式传入路径。</param>
        /// <param name="baseDirectory">程序基准目录。</param>
        /// <returns>配置文件绝对路径。</returns>
        public static string ResolveConfigFilePath(string explicitPath, string baseDirectory)
        {
            string effectiveBase = string.IsNullOrWhiteSpace(baseDirectory)
                ? AppDomain.CurrentDomain.BaseDirectory
                : baseDirectory;

            if (!string.IsNullOrWhiteSpace(explicitPath))
            {
                return Path.IsPathRooted(explicitPath)
                    ? explicitPath
                    : Path.GetFullPath(Path.Combine(effectiveBase, explicitPath));
            }

            string configSubDirFile = Path.Combine(effectiveBase, kConfigFolderName, kConfigFileName);
            if (File.Exists(configSubDirFile))
            {
                return configSubDirFile;
            }

            string rootFile = Path.Combine(effectiveBase, kConfigFileName);
            if (File.Exists(rootFile))
            {
                return rootFile;
            }

            return configSubDirFile;
        }

        /// <summary>
        /// 将相对路径基于基准目录转换为绝对路径。
        /// </summary>
        /// <param name="path">待解析路径。</param>
        /// <param name="baseDirectory">基准目录；为空时使用程序基目录。</param>
        /// <returns>规范化绝对路径。</returns>
        public static string ResolvePathFromBase(string path, string baseDirectory = null)
        {
            string effectiveBase = string.IsNullOrWhiteSpace(baseDirectory)
                ? AppDomain.CurrentDomain.BaseDirectory
                : baseDirectory;

            if (string.IsNullOrWhiteSpace(path))
            {
                return effectiveBase;
            }

            return Path.IsPathRooted(path)
                ? Path.GetFullPath(path)
                : Path.GetFullPath(Path.Combine(effectiveBase, path));
        }

        /// <summary>
        /// 将配置对象序列化为带缩进的可读 JSON 文本。
        /// </summary>
        /// <param name="config">配置对象。</param>
        /// <returns>格式化 JSON 字符串。</returns>
        public static string SerializeToFormattedJson(WatchdogConfig config)
        {
            WatchdogConfig target = config ?? new WatchdogConfig();
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("{");
            AppendJsonStringProperty(sb, "InterfaceName", target.InterfaceName, true);
            AppendJsonStringProperty(sb, "TargetSSID", target.TargetSSID, true);
            AppendJsonBoolProperty(sb, "AllowAnySavedProfile", target.AllowAnySavedProfile, true);
            AppendJsonBoolProperty(sb, "SwitchToTargetIfConnectedOther", target.SwitchToTargetIfConnectedOther, true);
            AppendJsonIntProperty(sb, "CheckIntervalSeconds", target.CheckIntervalSeconds, true);
            AppendJsonIntProperty(sb, "ConfirmDisconnectSeconds", target.ConfirmDisconnectSeconds, true);
            AppendJsonIntProperty(sb, "ConnectTimeoutSeconds", target.ConnectTimeoutSeconds, true);
            AppendJsonIntArrayProperty(sb, "RetryIntervalsSeconds", target.RetryIntervalsSeconds, true);
            AppendJsonIntProperty(sb, "ConsecutiveFailureAlertThreshold", target.ConsecutiveFailureAlertThreshold, true);
            AppendJsonIntProperty(sb, "RecoveryStabilizationSeconds", target.RecoveryStabilizationSeconds, true);
            AppendJsonBoolProperty(sb, "AutoConnectEnabled", target.AutoConnectEnabled, true);
            AppendJsonBoolProperty(sb, "AllowNetshFallback", target.AllowNetshFallback, true);
            AppendJsonBoolProperty(sb, "GatewayCheckEnabled", target.GatewayCheckEnabled, true);
            AppendJsonIntProperty(sb, "GatewayCheckIntervalSeconds", target.GatewayCheckIntervalSeconds, true);
            AppendJsonIntProperty(sb, "PingTimeoutMs", target.PingTimeoutMs, true);
            AppendJsonBoolProperty(sb, "ExternalCheckEnabled", target.ExternalCheckEnabled, true);
            AppendJsonIntProperty(sb, "ExternalCheckIntervalSeconds", target.ExternalCheckIntervalSeconds, true);
            AppendJsonIntProperty(sb, "ExternalCheckTimeoutMs", target.ExternalCheckTimeoutMs, true);
            AppendJsonStringArrayProperty(sb, "ExternalCheckTargets", target.ExternalCheckTargets, true);
            AppendJsonBoolProperty(sb, "EnableDisabledAdapter", target.EnableDisabledAdapter, true);
            AppendJsonBoolProperty(sb, "RenewIpOnMissingIp", target.RenewIpOnMissingIp, true);
            AppendJsonStringProperty(sb, "LogDirectory", target.LogDirectory, true);
            AppendJsonIntProperty(sb, "LogRetentionDays", target.LogRetentionDays, false);
            sb.Append("}");
            return sb.ToString();
        }

        private static WatchdogConfig MapDictionaryToConfig(
            Dictionary<string, object> map,
            List<string> warnings,
            List<string> errors)
        {
            WatchdogConfig config = new WatchdogConfig();

            config.InterfaceName = ReadString(map, "InterfaceName", config.InterfaceName, errors);
            config.TargetSSID = ReadString(map, "TargetSSID", config.TargetSSID, errors);
            config.AllowAnySavedProfile = ReadBool(map, "AllowAnySavedProfile", config.AllowAnySavedProfile, errors);
            config.SwitchToTargetIfConnectedOther = ReadBool(map, "SwitchToTargetIfConnectedOther", config.SwitchToTargetIfConnectedOther, errors);
            config.CheckIntervalSeconds = ReadInt(map, "CheckIntervalSeconds", config.CheckIntervalSeconds, errors);
            config.ConfirmDisconnectSeconds = ReadInt(map, "ConfirmDisconnectSeconds", config.ConfirmDisconnectSeconds, errors);
            config.ConnectTimeoutSeconds = ReadInt(map, "ConnectTimeoutSeconds", config.ConnectTimeoutSeconds, errors);
            config.RetryIntervalsSeconds = ReadIntList(map, "RetryIntervalsSeconds", config.RetryIntervalsSeconds, warnings, errors);
            config.ConsecutiveFailureAlertThreshold = ReadInt(map, "ConsecutiveFailureAlertThreshold", config.ConsecutiveFailureAlertThreshold, errors);
            config.RecoveryStabilizationSeconds = ReadInt(map, "RecoveryStabilizationSeconds", config.RecoveryStabilizationSeconds, errors);
            config.AutoConnectEnabled = ReadBool(map, "AutoConnectEnabled", config.AutoConnectEnabled, errors);
            config.AllowNetshFallback = ReadBool(map, "AllowNetshFallback", config.AllowNetshFallback, errors);
            config.GatewayCheckEnabled = ReadBool(map, "GatewayCheckEnabled", config.GatewayCheckEnabled, errors);
            config.GatewayCheckIntervalSeconds = ReadInt(map, "GatewayCheckIntervalSeconds", config.GatewayCheckIntervalSeconds, errors);
            config.PingTimeoutMs = ReadInt(map, "PingTimeoutMs", config.PingTimeoutMs, errors);
            config.ExternalCheckEnabled = ReadBool(map, "ExternalCheckEnabled", config.ExternalCheckEnabled, errors);
            config.ExternalCheckIntervalSeconds = ReadInt(map, "ExternalCheckIntervalSeconds", config.ExternalCheckIntervalSeconds, errors);
            config.ExternalCheckTimeoutMs = ReadInt(map, "ExternalCheckTimeoutMs", config.ExternalCheckTimeoutMs, errors);
            config.ExternalCheckTargets = ReadStringList(map, "ExternalCheckTargets", config.ExternalCheckTargets, errors);
            config.EnableDisabledAdapter = ReadBool(map, "EnableDisabledAdapter", config.EnableDisabledAdapter, errors);
            config.RenewIpOnMissingIp = ReadBool(map, "RenewIpOnMissingIp", config.RenewIpOnMissingIp, errors);
            config.LogDirectory = ReadString(map, "LogDirectory", config.LogDirectory, errors);
            config.LogRetentionDays = ReadInt(map, "LogRetentionDays", config.LogRetentionDays, errors);

            return config;
        }

        private static string ReadString(Dictionary<string, object> map, string key, string defaultValue, List<string> errors)
        {
            if (!map.TryGetValue(key, out object value) || value == null)
            {
                return defaultValue;
            }

            if (value is string strValue)
            {
                return strValue;
            }

            errors.Add("配置项 " + key + " 类型应为字符串，已忽略无效值并保留默认值。");
            return defaultValue;
        }

        private static bool ReadBool(Dictionary<string, object> map, string key, bool defaultValue, List<string> errors)
        {
            if (!map.TryGetValue(key, out object value) || value == null)
            {
                return defaultValue;
            }

            if (value is bool boolValue)
            {
                return boolValue;
            }

            if (value is string strValue && bool.TryParse(strValue, out bool parsedBool))
            {
                return parsedBool;
            }

            errors.Add("配置项 " + key + " 类型应为布尔值，已忽略无效值并保留默认值。");
            return defaultValue;
        }

        private static int ReadInt(Dictionary<string, object> map, string key, int defaultValue, List<string> errors)
        {
            if (!map.TryGetValue(key, out object value) || value == null)
            {
                return defaultValue;
            }

            if (value is int intValue)
            {
                return intValue;
            }

            if (value is long longValue && longValue >= int.MinValue && longValue <= int.MaxValue)
            {
                return (int)longValue;
            }

            if (value is string strValue && int.TryParse(strValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedInt))
            {
                return parsedInt;
            }

            errors.Add("配置项 " + key + " 类型应为整数，已忽略无效值并保留默认值。");
            return defaultValue;
        }

        private static List<int> ReadIntList(
            Dictionary<string, object> map,
            string key,
            List<int> defaultValue,
            List<string> warnings,
            List<string> errors)
        {
            if (!map.TryGetValue(key, out object value) || value == null)
            {
                return defaultValue;
            }

            List<int> result = new List<int>();
            if (value is IEnumerable enumerable && !(value is string))
            {
                foreach (object item in enumerable)
                {
                    if (item is int intItem)
                    {
                        result.Add(intItem);
                    }
                    else if (item is long longItem && longItem >= int.MinValue && longItem <= int.MaxValue)
                    {
                        result.Add((int)longItem);
                    }
                    else if (item != null && int.TryParse(item.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedItem))
                    {
                        result.Add(parsedItem);
                    }
                    else
                    {
                        errors.Add("配置项 " + key + " 中存在非整数元素，已跳过。");
                    }
                }

                return result;
            }

            // 兼容逗号分隔字符串配置形式（例如 "5,10,20,30"）。
            if (value is string csvText)
            {
                string[] parts = csvText.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string part in parts)
                {
                    if (int.TryParse(part.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedPart))
                    {
                        result.Add(parsedPart);
                    }
                    else
                    {
                        errors.Add("配置项 " + key + " 中存在无效数字 \"" + part + "\"，已跳过。");
                    }
                }

                warnings.Add("配置项 " + key + " 使用了字符串格式，建议统一使用 JSON 整数数组格式。");
                return result;
            }

            errors.Add("配置项 " + key + " 格式无效，已回退默认重试间隔。");
            return defaultValue;
        }

        private static List<string> ReadStringList(
            Dictionary<string, object> map,
            string key,
            List<string> defaultValue,
            List<string> errors)
        {
            if (!map.TryGetValue(key, out object value) || value == null)
            {
                return defaultValue;
            }

            List<string> result = new List<string>();
            if (value is IEnumerable enumerable && !(value is string))
            {
                foreach (object item in enumerable)
                {
                    if (item != null)
                    {
                        result.Add(item.ToString());
                    }
                }

                return result;
            }

            if (value is string csvText)
            {
                string[] parts = csvText.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string part in parts)
                {
                    result.Add(part.Trim());
                }

                return result;
            }

            errors.Add("配置项 " + key + " 格式无效，已保留默认目标列表。");
            return defaultValue;
        }

        private static int ValidateIntRange(
            int value,
            int minValue,
            int maxValue,
            int defaultValue,
            string fieldName,
            List<string> errors)
        {
            if (value < minValue || value > maxValue)
            {
                errors.Add(
                    "配置项 " + fieldName + " 的值 " + value + " 超出有效范围 [" + minValue + ", " + maxValue + "]，已回退为默认值 " + defaultValue + "。");
                return defaultValue;
            }

            return value;
        }

        private static void AppendJsonStringProperty(StringBuilder sb, string name, string value, bool appendComma)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            sb.Append("  \"");
            sb.Append(name);
            sb.Append("\": ");
            sb.Append(serializer.Serialize(value ?? string.Empty));
            if (appendComma)
            {
                sb.Append(",");
            }

            sb.AppendLine();
        }

        private static void AppendJsonBoolProperty(StringBuilder sb, string name, bool value, bool appendComma)
        {
            sb.Append("  \"");
            sb.Append(name);
            sb.Append("\": ");
            sb.Append(value ? "true" : "false");
            if (appendComma)
            {
                sb.Append(",");
            }

            sb.AppendLine();
        }

        private static void AppendJsonIntProperty(StringBuilder sb, string name, int value, bool appendComma)
        {
            sb.Append("  \"");
            sb.Append(name);
            sb.Append("\": ");
            sb.Append(value.ToString(CultureInfo.InvariantCulture));
            if (appendComma)
            {
                sb.Append(",");
            }

            sb.AppendLine();
        }

        private static void AppendJsonIntArrayProperty(StringBuilder sb, string name, List<int> values, bool appendComma)
        {
            sb.Append("  \"");
            sb.Append(name);
            sb.AppendLine("\": [");
            if (values != null)
            {
                for (int i = 0; i < values.Count; i++)
                {
                    sb.Append("    ");
                    sb.Append(values[i].ToString(CultureInfo.InvariantCulture));
                    if (i < values.Count - 1)
                    {
                        sb.Append(",");
                    }

                    sb.AppendLine();
                }
            }

            sb.Append("  ]");
            if (appendComma)
            {
                sb.Append(",");
            }

            sb.AppendLine();
        }

        private static void AppendJsonStringArrayProperty(StringBuilder sb, string name, List<string> values, bool appendComma)
        {
            JavaScriptSerializer serializer = new JavaScriptSerializer();
            sb.Append("  \"");
            sb.Append(name);
            sb.AppendLine("\": [");
            if (values != null)
            {
                for (int i = 0; i < values.Count; i++)
                {
                    sb.Append("    ");
                    sb.Append(serializer.Serialize(values[i] ?? string.Empty));
                    if (i < values.Count - 1)
                    {
                        sb.Append(",");
                    }

                    sb.AppendLine();
                }
            }

            sb.Append("  ]");
            if (appendComma)
            {
                sb.Append(",");
            }

            sb.AppendLine();
        }
    }
}
