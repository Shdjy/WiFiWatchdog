using System.Collections.Generic;

namespace wifiwatchdog.configuration
{
    /// <summary>
    /// 配置加载与校验结果，包含标准化后的安全配置及校验过程产生的提示信息。
    /// </summary>
    public sealed class ConfigValidationResult
    {
        private readonly WatchdogConfig m_config;
        private readonly string m_configFilePath;
        private readonly bool m_loadedFromFile;
        private readonly List<string> m_warnings;
        private readonly List<string> m_errors;

        /// <summary>
        /// 初始化 <see cref="ConfigValidationResult"/> 实例。
        /// </summary>
        /// <param name="config">经校验与安全兜底修正后的配置实体。</param>
        /// <param name="configFilePath">实际尝试读取的配置文件路径。</param>
        /// <param name="loadedFromFile">是否成功从磁盘文件读取配置。</param>
        /// <param name="warnings">校验警告消息列表。</param>
        /// <param name="errors">校验错误消息列表。</param>
        public ConfigValidationResult(
            WatchdogConfig config,
            string configFilePath,
            bool loadedFromFile,
            IEnumerable<string> warnings,
            IEnumerable<string> errors)
        {
            m_config = config ?? new WatchdogConfig();
            m_configFilePath = configFilePath ?? string.Empty;
            m_loadedFromFile = loadedFromFile;
            m_warnings = warnings != null ? new List<string>(warnings) : new List<string>();
            m_errors = errors != null ? new List<string>(errors) : new List<string>();
        }

        /// <summary>
        /// 获取校验并修正后的最终生效配置。
        /// </summary>
        public WatchdogConfig Config
        {
            get
            {
                return m_config;
            }
        }

        /// <summary>
        /// 获取配置文件路径。
        /// </summary>
        public string ConfigFilePath
        {
            get
            {
                return m_configFilePath;
            }
        }

        /// <summary>
        /// 获取是否成功从磁盘加载配置。
        /// </summary>
        public bool LoadedFromFile
        {
            get
            {
                return m_loadedFromFile;
            }
        }

        /// <summary>
        /// 获取配置校验过程中的警告信息（只读）。
        /// </summary>
        public IReadOnlyList<string> Warnings
        {
            get
            {
                return m_warnings.AsReadOnly();
            }
        }

        /// <summary>
        /// 获取配置校验过程中的错误信息（只读）。
        /// </summary>
        public IReadOnlyList<string> Errors
        {
            get
            {
                return m_errors.AsReadOnly();
            }
        }

        /// <summary>
        /// 获取是否无严重校验错误。
        /// </summary>
        public bool IsValid
        {
            get
            {
                return m_errors.Count == 0;
            }
        }
    }
}
