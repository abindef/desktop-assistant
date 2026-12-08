using System;
using System.Drawing;

namespace DesktopAssistant.Services
{
    /// <summary>从嵌入资源读取应用图标（由 tools/make_icon.py 生成）。</summary>
    public static class IconFactory
    {
        private static Icon? _cached;

        public static Icon AppIcon => _cached ??= Load();

        private static Icon Load()
        {
            try
            {
                var uri = new Uri("pack://application:,,,/assets/app.ico", UriKind.Absolute);
                var info = System.Windows.Application.GetResourceStream(uri);
                if (info?.Stream != null)
                {
                    using var stream = info.Stream;
                    return new Icon(stream, new System.Drawing.Size(32, 32));
                }
            }
            catch
            {
                // 资源缺失时退回系统图标
            }

            return SystemIcons.Application;
        }
    }
}
