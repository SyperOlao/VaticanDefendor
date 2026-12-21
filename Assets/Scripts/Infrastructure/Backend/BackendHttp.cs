using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine.Networking;

namespace VaticanDefendor.Backend
{
    public readonly struct BackendHttpResponse
    {
        public readonly HttpStatusCode StatusCode;
        public readonly string Body;
        public readonly string RetryAfter;

        public bool Succeeded => (int)StatusCode >= 200 && (int)StatusCode < 300;

        public BackendHttpResponse(HttpStatusCode StatusCode, string Body, string RetryAfter)
        {
            this.StatusCode = StatusCode;
            this.Body = Body;
            this.RetryAfter = RetryAfter;
        }
    }

    public static class BackendHttp
    {
#if UNITY_SERVER || UNITY_EDITOR
        public static string Read(HttpResponseMessage Response)
        {
            string Json = Response.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (!Response.IsSuccessStatusCode)
            {
                string Detail = null;
                try
                {
                    Detail = UnityEngine.JsonUtility.FromJson<ErrorResponse>(Json)?.detail;
                }
                catch (ArgumentException)
                {
                }
                if (string.IsNullOrEmpty(Detail))
                {
                    Detail = "request failed";
                }
                throw new InvalidOperationException($"Backend HTTP {(int)Response.StatusCode} {Response.StatusCode}: {Detail}.");
            }
            return Json;
        }
#endif

        public static async Task<BackendHttpResponse> RequestAsync(HttpMethod Method, string Address,
            string Body, string Token, CancellationToken Cancellation, int TimeoutSeconds = 30,
            bool bAsyncAssignment = false, ulong MaximumBytes = 0)
        {
            Cancellation.ThrowIfCancellationRequested();
            using var Request = new UnityWebRequest(Address, Method.Method);
            Request.downloadHandler = new DownloadHandlerBuffer();
            Request.timeout = TimeoutSeconds;
            if (Body != null)
            {
                Request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(Body));
                Request.SetRequestHeader("Content-Type", "application/json");
            }
            if (!string.IsNullOrEmpty(Token))
            {
                Request.SetRequestHeader("Authorization", "Bearer " + Token);
            }
            if (bAsyncAssignment)
            {
                Request.SetRequestHeader("Prefer", "respond-async");
            }
            UnityWebRequestAsyncOperation Operation = Request.SendWebRequest();
            while (!Operation.isDone)
            {
                if (Cancellation.IsCancellationRequested)
                {
                    Request.Abort();
                    Cancellation.ThrowIfCancellationRequested();
                }
                if (MaximumBytes > 0 && Request.downloadedBytes > MaximumBytes)
                {
                    Request.Abort();
                    throw new HttpRequestException("Backend response exceeded the size limit.");
                }
                await Task.Yield();
            }
            Cancellation.ThrowIfCancellationRequested();
            if (Request.result == UnityWebRequest.Result.ConnectionError ||
                Request.result == UnityWebRequest.Result.DataProcessingError)
            {
                throw new HttpRequestException("Backend connection failed: " + Request.error);
            }
            if (MaximumBytes > 0 && Request.downloadedBytes > MaximumBytes)
            {
                throw new HttpRequestException("Backend response exceeded the size limit.");
            }
            return new BackendHttpResponse((HttpStatusCode)Request.responseCode, Request.downloadHandler.text,
                Request.GetResponseHeader("Retry-After"));
        }

        public static async Task DelayAsync(int Milliseconds, CancellationToken Cancellation)
        {
            DateTime Deadline = DateTime.UtcNow.AddMilliseconds(Milliseconds);
            while (DateTime.UtcNow < Deadline)
            {
                Cancellation.ThrowIfCancellationRequested();
                await Task.Yield();
            }
        }
    }
}
