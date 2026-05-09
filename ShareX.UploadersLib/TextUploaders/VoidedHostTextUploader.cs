#region License Information (GPL v3)

/*
    ShareX - A program that allows you to take screenshots and share any file type
    Copyright (c) 2007-2026 ShareX Team

    This program is free software; you can redistribute it and/or
    modify it under the terms of the GNU General Public License
    as published by the Free Software Foundation; either version 2
    of the License, or (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program; if not, write to the Free Software
    Foundation, Inc., 51 Franklin Street, Fifth Floor, Boston, MA  02110-1301, USA.

    Optionally you can also view the license at <http://www.gnu.org/licenses/>.
*/

#endregion License Information (GPL v3)

using ShareX.HelpersLib;
using ShareX.UploadersLib.ImageUploaders;
using ShareX.UploadersLib.Properties;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace ShareX.UploadersLib.TextUploaders
{
    public class VoidedHostTextUploaderService : TextUploaderService
    {
        public override TextDestination EnumValue { get; } = TextDestination.VoidedHost;

        public override Icon ServiceIcon => Resources.VoidedHost;

        public override bool CheckConfig(UploadersConfig config) => VoidedHostUploader.IsUploadConfigured(config);

        public override GenericUploader CreateUploader(UploadersConfig config, TaskReferenceHelper taskInfo)
        {
            bool useGuest = VoidedHostUploader.ShouldUseGuestMode(config);
            string key = VoidedHostUploader.GetEffectiveUploadKey(config);

            return new VoidedHostTextUploader(key, useGuest);
        }

        public override TabPage GetUploadersConfigTabPage(UploadersConfigForm form) => form.tpVoidedHost;
    }

    public sealed class VoidedHostTextUploader : TextUploader
    {
        private readonly VoidedHostMultipartUploader _multipart;

        public VoidedHostTextUploader(string uploadKey, bool useGuestMode)
        {
            _multipart = new VoidedHostMultipartUploader(uploadKey, useGuestMode, VoidedHostUploader.PasteUploadApiUrl);
            _multipart.ProgressChanged += OnProgressChanged;
            _multipart.EarlyURLCopyRequested += OnEarlyURLCopyRequested;
        }

        public override UploadResult UploadText(string text, string fileName)
        {
            Errors.Errors.Clear();
            if (string.IsNullOrEmpty(fileName))
            {
                fileName = "paste.txt";
            }
            else if (!Path.HasExtension(fileName))
            {
                fileName += ".txt";
            }

            using (MemoryStream stream = new MemoryStream(Encoding.UTF8.GetBytes(text ?? "")))
            {
                _multipart.BufferSize = BufferSize;
                UploadResult result = _multipart.Upload(stream, fileName);
                Errors.Add(_multipart.Errors);
                return result;
            }
        }

        public override void StopUpload()
        {
            _multipart.StopUpload();
            base.StopUpload();
        }
    }
}
