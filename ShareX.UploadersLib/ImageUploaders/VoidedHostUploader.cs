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

using Newtonsoft.Json.Linq;
using ShareX.UploadersLib.Properties;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Drawing;
using System.IO;
using System.Net;
using System.Text;
using System.Windows.Forms;

namespace ShareX.UploadersLib.ImageUploaders
{
    public class VoidedHostImageUploaderService : ImageUploaderService
    {
        public override ImageDestination EnumValue { get; } = ImageDestination.VoidedHost;

        public override Icon ServiceIcon => Resources.VoidedHost;

        public override bool CheckConfig(UploadersConfig config) => VoidedHostUploader.IsUploadConfigured(config);

        public override GenericUploader CreateUploader(UploadersConfig config, TaskReferenceHelper taskInfo)
        {
            bool useGuest = VoidedHostUploader.ShouldUseGuestMode(config);
            string key = VoidedHostUploader.GetEffectiveUploadKey(config);

            return new VoidedHostUploader(key, useGuest);
        }

        public override TabPage GetUploadersConfigTabPage(UploadersConfigForm form) => form.tpVoidedHost;
    }

    internal sealed class VoidedHostMultipartUploader : FileUploader
    {
        private readonly string _uploadKey;
        private readonly bool _useGuestMode;
        private readonly string _apiUrl;

        public VoidedHostMultipartUploader(string uploadKey, bool useGuestMode, string apiUrl)
        {
            _uploadKey = uploadKey ?? "";
            _useGuestMode = useGuestMode;
            _apiUrl = apiUrl ?? "";
        }

        public override UploadResult Upload(Stream stream, string fileName)
        {
            UploadResult result = new UploadResult();
            Errors.Errors.Clear();

            if (string.IsNullOrWhiteSpace(_uploadKey))
            {
                if (_useGuestMode)
                {
                    Errors.Add("Guest uploads aren't enabled in this build of ShareX. Turn off guest upload, then paste your own voided.host upload key (or use a build that includes guest uploads).");
                }
                else
                {
                    Errors.Add("Paste your voided.host upload key in ShareX destinations, or turn on guest upload if your build supports it.");
                }

                return result;
            }

            NameValueCollection headers = new NameValueCollection();
            headers["Authorization"] = _uploadKey.Trim();

            Dictionary<string, string> args = new Dictionary<string, string>
            {
                ["p"] = "sharex",
                ["v"] = "1",
                ["t"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString()
            };

            ReturnResponseOnError = true;
            result = SendRequestFile(_apiUrl, stream, fileName, "file", args, headers);

            if (VoidedHostResponseParser.TryBuildUserFacingError(result.Response, out string structuredError))
            {
                Errors.Errors.Clear();
                Errors.Add(structuredError);
                result.IsSuccess = false;
                return result;
            }

            ApplyUnauthorizedRotationHint(result);

            if (!result.IsSuccess || string.IsNullOrEmpty(result.Response))
            {
                return result;
            }

            if (!VoidedHostResponseParser.TryParseUploadResponse(result.Response, out string shareLink, out string deletionUrl, out string apiUserError))
            {
                if (!string.IsNullOrEmpty(apiUserError))
                {
                    Errors.Add(apiUserError);
                }
                else
                {
                    Errors.Add("voided.host replied in an unexpected format. Try updating ShareX; if it keeps happening, forward the upload log to voided.host support.");
                }

                result.IsSuccess = false;
                return result;
            }

            result.URL = shareLink;
            if (!string.IsNullOrWhiteSpace(deletionUrl))
            {
                result.DeletionURL = deletionUrl;
            }

            result.IsSuccess = true;
            return result;
        }

        private void ApplyUnauthorizedRotationHint(UploadResult result)
        {
            ResponseInfo info = LastResponseInfo ?? result.ResponseInfo;
            if (info?.StatusCode != HttpStatusCode.Unauthorized)
            {
                return;
            }

            Errors.Errors.Clear();

            if (_useGuestMode)
            {
                Errors.Add("voided.host blocked guest uploads (access expired or changed). Turn off guest upload and paste your personal upload key, or install the latest ShareX. More help: " + VoidedHostUploader.UploadKeySettingsUrl);
            }
            else
            {
                Errors.Add("voided.host didn't accept your upload key—it may have been reset. Open your upload-key page, copy the current key, and paste it in ShareX: " + VoidedHostUploader.UploadKeySettingsUrl);
            }
        }
    }

    public sealed class VoidedHostUploader : ImageUploader
    {
        /// <summary>
        /// Upload key used when the user enables "Upload as guest" in ShareX. Must be provisioned by voided.host
        /// for the shared guest account. Guest mode stays off in the UI and in CheckConfig until this is non-empty.
        /// Omit from public repos — set at release build time only.
        /// </summary>
        public const string GuestUploadApiKey = "MTA3NQ.MTc3ODMzMzE1MDI3NA.wIeJFNAwaYymgvgMIhLCxRamvUXWtZMtSGmjQNZDfGDKGVqx";

        public const string ImageUploadApiUrl = "https://api.voided.host/v2/images";
        public const string PasteUploadApiUrl = "https://api.voided.host/v2/pastes";
        public const string FileUploadApiUrl = "https://api.voided.host/v2/files";
        public const string UploadKeySettingsUrl = "https://voided.host/settings/security";
        public const string ShareXSetupRegisterUrl = "https://voided.host/register?inviter=Lixqa&next=/flows/sharex-uploader-setup/";
        public const string ImageDeletionUrlFormat = "https://voided.host/settings/image/{0}";

        private readonly VoidedHostMultipartUploader _multipart;

        public string UploadKey { get; private set; }

        public bool UseGuestMode { get; private set; }

        public VoidedHostUploader(string uploadKey, bool useGuestMode)
        {
            UploadKey = uploadKey ?? "";
            UseGuestMode = useGuestMode;
            _multipart = new VoidedHostMultipartUploader(uploadKey, useGuestMode, ImageUploadApiUrl);
            _multipart.ProgressChanged += OnProgressChanged;
            _multipart.EarlyURLCopyRequested += OnEarlyURLCopyRequested;
        }

        public static bool IsUploadConfigured(UploadersConfig config)
        {
            if (config == null)
            {
                return false;
            }

            if (ShouldUseGuestMode(config))
            {
                return true;
            }

            return !string.IsNullOrWhiteSpace(config.VoidedHostUploadKey);
        }

        public static bool ShouldUseGuestMode(UploadersConfig config)
        {
            return config != null && config.VoidedHostUseGuest && IsGuestUploadKeyConfigured();
        }

        public static bool IsGuestUploadKeyConfigured()
        {
            return !string.IsNullOrWhiteSpace(GuestUploadApiKey);
        }

        public static string GetEffectiveUploadKey(UploadersConfig config)
        {
            if (ShouldUseGuestMode(config))
            {
                return GuestUploadApiKey.Trim();
            }

            return config?.VoidedHostUploadKey?.Trim() ?? "";
        }

        public override UploadResult Upload(Stream stream, string fileName)
        {
            Errors.Errors.Clear();
            _multipart.BufferSize = BufferSize;
            UploadResult result = _multipart.Upload(stream, fileName);
            Errors.Add(_multipart.Errors);
            return result;
        }

        public override void StopUpload()
        {
            _multipart.StopUpload();
            base.StopUpload();
        }
    }

    internal static class VoidedHostResponseParser
    {
        public static bool TryBuildUserFacingError(string json, out string message)
        {
            message = null;

            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            try
            {
                json = json.TrimStart();
                if (json.Length == 0 || json[0] != '{')
                {
                    return false;
                }

                JObject jo = JObject.Parse(json);
                JToken errorTok = jo["error"];

                if (!IsTruthyError(errorTok))
                {
                    return false;
                }

                var sb = new StringBuilder();

                string main = jo["message"]?.ToString()?.Trim();
                if (!string.IsNullOrEmpty(main))
                {
                    sb.Append("voided.host: ").Append(main);
                }

                JArray details = jo["_errors"] as JArray;
                if (details != null)
                {
                    foreach (JToken item in details)
                    {
                        string detail = item["message"]?.ToString()?.Trim();
                        if (string.IsNullOrEmpty(detail))
                        {
                            continue;
                        }

                        if (string.Equals(detail, main, StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        if (sb.Length > 0)
                        {
                            sb.Append(Environment.NewLine);
                        }

                        sb.Append(detail);
                    }
                }

                message = sb.Length > 0 ? sb.ToString() : "voided.host returned an error.";
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsTruthyError(JToken errorTok)
        {
            if (errorTok == null || errorTok.Type == JTokenType.Null)
            {
                return false;
            }

            if (errorTok.Type == JTokenType.Boolean)
            {
                return errorTok.Value<bool>();
            }

            if (errorTok.Type == JTokenType.Integer)
            {
                return errorTok.Value<long>() != 0;
            }

            string s = errorTok.ToString()?.Trim();

            return !string.IsNullOrEmpty(s) && (s.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                (int.TryParse(s, out int n) && n != 0));
        }

        public static bool TryParseUploadResponse(string json, out string shareLink, out string deletionUrl, out string errorMessage)
        {
            shareLink = null;
            deletionUrl = null;
            errorMessage = null;

            if (string.IsNullOrWhiteSpace(json))
            {
                return false;
            }

            try
            {
                JObject jo = JObject.Parse(json);

                if (IsTruthyError(jo["error"]))
                {
                    if (!TryBuildUserFacingError(json, out errorMessage) || string.IsNullOrEmpty(errorMessage))
                    {
                        errorMessage = "voided.host returned an error.";
                    }

                    return false;
                }

                JToken data = jo["data"];
                if (data != null)
                {
                    string sl = data["shareLink"]?.ToString()?.Trim();
                    if (!string.IsNullOrEmpty(sl))
                    {
                        shareLink = sl;
                    }

                    JToken idTok = data["id"];
                    if (idTok != null && idTok.Type != JTokenType.Null)
                    {
                        string idPart = idTok.ToString();
                        if (!string.IsNullOrEmpty(idPart))
                        {
                            deletionUrl = string.Format(VoidedHostUploader.ImageDeletionUrlFormat, idPart);
                        }
                    }
                }

                return !string.IsNullOrEmpty(shareLink);
            }
            catch
            {
                return false;
            }
        }
    }
}
