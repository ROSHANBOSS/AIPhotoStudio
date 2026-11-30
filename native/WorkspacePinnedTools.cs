using System;
using System.Linq;
using System.Collections.Generic;

namespace AIPhotoStudio
{
    public sealed partial class StudioWorkspace
    {
        private static readonly HashSet<string> Pinnable=new HashSet<string>{
            "exposure","highlights","shadows","temperature","frame_ratio","local_exposure","sharpness"
        };

        internal string[] PinnedTools(string update)
        {
            lock(gate)
            {
                if(update==null)update=(string)db.Scalar("SELECT value FROM settings WHERE name='pinned-tools'")??"exposure,frame_ratio";
                else
                {
                    if(update.Length>128)throw new ArgumentException("无效的常用工具选择。");
                    var proposed=update.Split(new[]{','},StringSplitOptions.RemoveEmptyEntries);
                    if(proposed.Any(k=>!Pinnable.Contains(k))||proposed.Distinct().Count()!=proposed.Length)
                        throw new ArgumentException("无效的常用工具选择。");
                    db.Run("INSERT OR REPLACE INTO settings(name,value) VALUES('pinned-tools',?)",update);
                }
                return update.Split(',').Where(Pinnable.Contains).Distinct().ToArray();
            }
        }
    }
}
