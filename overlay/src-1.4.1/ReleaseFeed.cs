using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace DFOverlay
{
    internal sealed class ReleaseUpdate
    {
        public readonly Version Version;
        public readonly string AssetName, DownloadUrl, Digest;
        public readonly long Size;

        public ReleaseUpdate(Version version, string assetName, string downloadUrl, string digest, long size)
        {
            Version = version;
            AssetName = assetName;
            DownloadUrl = downloadUrl;
            Digest = digest;
            Size = size;
        }
    }

    internal static class ReleaseFeed
    {
        const string Repository = "vladislavkalendzan2-create/delta-force";
        const string LatestRelease = "https://api.github.com/repos/" + Repository + "/releases/latest";
        const string Downloads = "https://github.com/" + Repository + "/releases/download/";
        const string NamePrefix = "DF-Tactical-Overlay-";
        const long MaxPackageBytes = 50L * 1024 * 1024;
        const long MaxMetadataBytes = 1024L * 1024;
        static readonly Regex StableTag = new Regex(@"\Aoverlay-v((?:0|[1-9][0-9]{0,8})\.(?:0|[1-9][0-9]{0,8})\.(?:0|[1-9][0-9]{0,8}))\z");
        static readonly Regex ShaDigest = new Regex(@"\Asha256:[0-9a-fA-F]{64}\z");

        public static async Task<ReleaseUpdate> FindLatestAsync(Version current)
        {
            if (current == null) throw new ArgumentNullException("current");
            using (var client = NewClient())
            using (var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20)))
            {
                client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
                client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2026-03-10");
                try
                {
                    using (HttpResponseMessage response = await client.GetAsync(LatestRelease, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false))
                    {
                        if (response.StatusCode == HttpStatusCode.NotFound) return null;
                        response.EnsureSuccessStatusCode();
                        using (var metadata = new MemoryStream())
                        {
                            await ReadResponseAsync(response, metadata, MaxMetadataBytes, deadline.Token).ConfigureAwait(false);
                            metadata.Position = 0;
                            var json = new DataContractJsonSerializer(typeof(ReleaseRecord));
                            return ReadUpdate((ReleaseRecord)json.ReadObject(metadata), current);
                        }
                    }
                }
                catch (Exception error)
                {
                    if (deadline.IsCancellationRequested)
                        throw new TimeoutException("GitHub не ответил на проверку обновления.", error);
                    throw;
                }
            }
        }

        static ReleaseUpdate ReadUpdate(ReleaseRecord release, Version current)
        {
            if (release == null || release.Draft || release.Prerelease || String.IsNullOrWhiteSpace(release.PublishedAt))
                return null;
            Match tag = StableTag.Match(release.TagName ?? "");
            Version version;
            var installed = new Version(current.Major, current.Minor, Math.Max(0, current.Build));
            if (!tag.Success || !Version.TryParse(tag.Groups[1].Value, out version) || version <= installed)
                return null;
            string expectedName = NamePrefix + version.ToString(3) + "-Windows.zip";
            ReleaseUpdate result = null;
            foreach (AssetRecord asset in release.Assets ?? new AssetRecord[0])
            {
                if (asset == null || asset.Name != expectedName || asset.State != "uploaded") continue;
                if (result != null) throw new InvalidDataException("В релизе несколько одинаковых архивов.");
                result = new ReleaseUpdate(version, asset.Name, asset.BrowserDownloadUrl, asset.Digest, asset.Size);
                ValidateUpdate(result);
            }
            return result;
        }

        public static async Task<string> DownloadExecutableAsync(ReleaseUpdate update, string destination)
        {
            ValidateUpdate(update);
            string absolute = Path.GetFullPath(destination);
            string directory = Path.GetDirectoryName(absolute);
            string zip = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".zip");
            string extracted = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".part");
            bool ownZip = false, ownExtracted = false;
            try
            {
                using (var client = NewClient())
                using (var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2)))
                {
                    try
                    {
                        using (HttpResponseMessage response = await GetPackageAsync(client, new Uri(update.DownloadUrl), deadline.Token).ConfigureAwait(false))
                        using (var file = new FileStream(zip, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                        {
                            ownZip = true;
                            long total = await ReadResponseAsync(response, file, update.Size, deadline.Token).ConfigureAwait(false);
                            if (total != update.Size) throw new InvalidDataException("Размер загруженного архива не совпадает с релизом.");
                        }
                    }
                    catch (Exception error)
                    {
                        if (deadline.IsCancellationRequested)
                            throw new TimeoutException("GitHub не успел передать обновление.", error);
                        throw;
                    }
                }

                if (!String.Equals(Fingerprint(zip), update.Digest.Substring(7), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Контрольная сумма архива не совпадает с релизом.");
                string exeName = NamePrefix + update.Version.ToString(3) + ".exe";
                using (Stream compressed = File.OpenRead(zip))
                using (var archive = new ZipArchive(compressed, ZipArchiveMode.Read, true))
                {
                    ZipArchiveEntry exe = FindExecutable(archive, exeName);
                    using (var output = new FileStream(extracted, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
                    {
                        ownExtracted = true;
                        using (Stream source = exe.Open())
                        {
                            long total = await CopyLimitedAsync(source, output, exe.Length, CancellationToken.None).ConfigureAwait(false);
                            if (total != exe.Length) throw new InvalidDataException("Файл приложения в архиве повреждён.");
                        }
                    }
                }
                ValidateExecutable(extracted, update.Version);
                string fingerprint = Fingerprint(extracted);
                File.Move(extracted, absolute);
                ownExtracted = false;
                return fingerprint;
            }
            finally
            {
                if (ownZip) DeleteWorkingFile(zip);
                if (ownExtracted) DeleteWorkingFile(extracted);
            }
        }

        static void ValidateUpdate(ReleaseUpdate update)
        {
            if (update == null || update.Version == null || update.Version.Build < 0 || update.Version.Revision != -1)
                throw new InvalidDataException("Неверная версия обновления.");
            string number = update.Version.ToString(3);
            string expectedAsset = NamePrefix + number + "-Windows.zip";
            string expectedUrl = Downloads + "overlay-v" + number + "/" + expectedAsset;
            if (update.AssetName != expectedAsset || update.DownloadUrl != expectedUrl)
                throw new InvalidDataException("Ссылка на архив обновления не соответствует официальному репозиторию.");
            if (update.Size < 1 || update.Size > MaxPackageBytes)
                throw new InvalidDataException("Неподдерживаемый размер архива обновления.");
            if (!ShaDigest.IsMatch(update.Digest ?? ""))
                throw new InvalidDataException("GitHub не предоставил контрольную сумму обновления.");
        }

        static HttpClient NewClient()
        {
            if (ServicePointManager.SecurityProtocol != 0)
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var client = new HttpClient(new HttpClientHandler
            {
                AllowAutoRedirect = false,
                UseCookies = false,
                UseDefaultCredentials = false
            });
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.UserAgent.ParseAdd("DF-Tactical-Overlay");
            return client;
        }

        static async Task<HttpResponseMessage> GetPackageAsync(HttpClient client, Uri uri, CancellationToken token)
        {
            for (int redirects = 0; redirects <= 4; redirects++)
            {
                HttpResponseMessage response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                int status = (int)response.StatusCode;
                if (status == 200) return response;
                using (response)
                {
                    if (status != 301 && status != 302 && status != 303 && status != 307 && status != 308)
                    {
                        response.EnsureSuccessStatusCode();
                        throw new InvalidDataException("GitHub вернул неполный архив обновления.");
                    }
                    Uri location = response.Headers.Location;
                    if (location == null) throw new InvalidDataException("GitHub не указал адрес файла.");
                    Uri next = location.IsAbsoluteUri ? location : new Uri(uri, location);
                    if (!AllowedAssetHost(next))
                        throw new InvalidDataException("Адрес загрузки выходит за пределы GitHub.");
                    uri = next;
                }
            }
            throw new InvalidDataException("GitHub перенаправил запрос слишком много раз.");
        }

        static bool AllowedAssetHost(Uri uri)
        {
            if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
                return false;
            string host = uri.IdnHost;
            return host == "release-assets.githubusercontent.com" || host == "objects.githubusercontent.com" ||
                host == "github-releases.githubusercontent.com";
        }

        static async Task<long> ReadResponseAsync(HttpResponseMessage response, Stream destination, long limit, CancellationToken token)
        {
            if (response.Content.Headers.ContentLength > limit)
                throw new InvalidDataException("Скачиваемый файл больше допустимого размера.");
            using (token.Register(response.Dispose))
            using (Stream network = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                return await CopyLimitedAsync(network, destination, limit, token).ConfigureAwait(false);
        }

        static async Task<long> CopyLimitedAsync(Stream source, Stream destination, long limit, CancellationToken token)
        {
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false)) != 0)
            {
                if (read > limit - total) throw new InvalidDataException("Файл больше допустимого размера.");
                await destination.WriteAsync(buffer, 0, read, token).ConfigureAwait(false);
                total += read;
            }
            return total;
        }

        static ZipArchiveEntry FindExecutable(ZipArchive archive, string name)
        {
            ZipArchiveEntry found = null;
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (!String.Equals(entry.FullName, name, StringComparison.OrdinalIgnoreCase)) continue;
                if (found != null || entry.FullName != name)
                    throw new InvalidDataException("Архив неоднозначно указывает файл приложения.");
                found = entry;
            }
            if (found == null || found.Length < 1 || found.Length > MaxPackageBytes)
                throw new InvalidDataException("В архиве нет ожидаемого файла приложения.");
            return found;
        }

        static void ValidateExecutable(string path, Version advertised)
        {
            AssemblyName identity = AssemblyName.GetAssemblyName(path);
            string name = NamePrefix + advertised.ToString(3);
            if (identity.Name != name || identity.Version != new Version(advertised.Major, advertised.Minor, advertised.Build, 0))
                throw new InvalidDataException("Версия приложения в архиве не совпадает с релизом.");
        }

        static string Fingerprint(string path)
        {
            using (Stream file = File.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
        }

        static void DeleteWorkingFile(string path)
        {
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        [DataContract]
        sealed class ReleaseRecord
        {
            [DataMember(Name = "tag_name")] public string TagName { get; set; }
            [DataMember(Name = "draft")] public bool Draft { get; set; }
            [DataMember(Name = "prerelease")] public bool Prerelease { get; set; }
            [DataMember(Name = "published_at")] public string PublishedAt { get; set; }
            [DataMember(Name = "assets")] public AssetRecord[] Assets { get; set; }
        }

        [DataContract]
        sealed class AssetRecord
        {
            [DataMember(Name = "name")] public string Name { get; set; }
            [DataMember(Name = "state")] public string State { get; set; }
            [DataMember(Name = "browser_download_url")] public string BrowserDownloadUrl { get; set; }
            [DataMember(Name = "digest")] public string Digest { get; set; }
            [DataMember(Name = "size")] public long Size { get; set; }
        }
    }
}
