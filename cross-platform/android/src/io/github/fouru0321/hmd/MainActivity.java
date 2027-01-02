package io.github.fouru0321.hmd;

import android.Manifest;
import android.app.Activity;
import android.content.ContentResolver;
import android.content.ContentValues;
import android.content.Context;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.Color;
import android.net.Uri;
import android.os.Build;
import android.os.Bundle;
import android.os.Environment;
import android.os.SystemClock;
import android.provider.MediaStore;
import android.util.Base64;
import android.view.ViewGroup;
import android.webkit.JavascriptInterface;
import android.webkit.ValueCallback;
import android.webkit.WebChromeClient;
import android.webkit.WebResourceRequest;
import android.webkit.WebSettings;
import android.webkit.WebView;
import android.webkit.WebViewClient;
import android.widget.Toast;

import org.json.JSONObject;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.FileOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.security.MessageDigest;
import java.util.Iterator;
import java.util.Locale;

/**
 * HMD Launcher v1.2.2 — Android 版（账户 / 3D 皮肤 / hmod / 往期版本下载管理伴侣）。
 * Horizon 官方没有 Android 客户端，因此本 Activity 只提供 WebView 界面与原生网络/下载能力，不伪造游戏启动。
 */
public class MainActivity extends Activity {
    private static final String HOME_URL = "file:///android_asset/web/index.html";
    private static final String UA = "HMDLauncher/1.2.2 (Android)";
    private static final int REQ_FILE = 1001;
    private static final int REQ_STORAGE = 1002;
    private static final int MAX_TEXT_BYTES = 8 * 1024 * 1024;
    private static final int MAX_BINARY_BYTES = 24 * 1024 * 1024;
    private static final int MAX_PROBE_BYTES = 4 * 1024 * 1024;

    private WebView webView;
    private ValueCallback<Uri[]> filePathCallback;
    private long lastBackTime = 0;

    @Override
    protected void onCreate(Bundle savedInstanceState) {
        super.onCreate(savedInstanceState);
        getWindow().setStatusBarColor(Color.parseColor("#070b12"));
        getWindow().setNavigationBarColor(Color.parseColor("#070b12"));
        if (Build.VERSION.SDK_INT >= 29) {
            getWindow().setNavigationBarContrastEnforced(false);
            getWindow().setStatusBarContrastEnforced(false);
        }
        if (Build.VERSION.SDK_INT <= 28 && checkSelfPermission(Manifest.permission.WRITE_EXTERNAL_STORAGE) != PackageManager.PERMISSION_GRANTED) {
            requestPermissions(new String[]{Manifest.permission.WRITE_EXTERNAL_STORAGE}, REQ_STORAGE);
        }

        webView = new WebView(this);
        webView.setLayoutParams(new ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
        webView.setBackgroundColor(Color.parseColor("#070b12"));

        WebSettings s = webView.getSettings();
        s.setJavaScriptEnabled(true);
        s.setDomStorageEnabled(true);
        s.setDatabaseEnabled(true);
        s.setAllowFileAccess(true);
        s.setAllowContentAccess(true);
        s.setAllowFileAccessFromFileURLs(true);
        s.setAllowUniversalAccessFromFileURLs(true);
        s.setMixedContentMode(WebSettings.MIXED_CONTENT_ALWAYS_ALLOW);
        s.setMediaPlaybackRequiresUserGesture(false);
        s.setSupportZoom(false);
        s.setBuiltInZoomControls(false);
        s.setDisplayZoomControls(false);
        s.setLoadWithOverviewMode(false);
        s.setUseWideViewPort(true);
        s.setTextZoom(100);
        if (Build.VERSION.SDK_INT >= 26) {
            s.setSafeBrowsingEnabled(false);
        }
        s.setCacheMode(WebSettings.LOAD_DEFAULT);
        WebView.setWebContentsDebuggingEnabled(true);

        webView.addJavascriptInterface(new AndroidBridge(), "AndroidHMD");
        webView.setWebChromeClient(new WebChromeClient() {
            @Override
            public boolean onShowFileChooser(WebView view, ValueCallback<Uri[]> callback, FileChooserParams params) {
                if (filePathCallback != null) {
                    filePathCallback.onReceiveValue(null);
                }
                filePathCallback = callback;
                Intent intent;
                try {
                    intent = params.createIntent();
                } catch (Exception e) {
                    intent = null;
                }
                if (intent == null) {
                    intent = new Intent(Intent.ACTION_GET_CONTENT);
                    intent.addCategory(Intent.CATEGORY_OPENABLE);
                    intent.setType("image/*");
                }
                try {
                    startActivityForResult(Intent.createChooser(intent, "选择文件"), REQ_FILE);
                    return true;
                } catch (Exception e) {
                    filePathCallback = null;
                    Toast.makeText(MainActivity.this, "无法打开文件选择器", Toast.LENGTH_SHORT).show();
                    return false;
                }
            }
        });
        webView.setWebViewClient(new WebViewClient() {
            @Override
            public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest request) {
                Uri uri = request.getUrl();
                String scheme = uri == null ? "" : String.valueOf(uri.getScheme()).toLowerCase(Locale.ROOT);
                if (scheme.equals("file") || scheme.equals("about") || scheme.equals("data") || scheme.equals("blob")) {
                    return false;
                }
                if (scheme.equals("http") || scheme.equals("https")) {
                    openExternalUrl(uri.toString());
                }
                return true;
            }
        });

        setContentView(webView);
        webView.loadUrl(HOME_URL);
    }

    @Override
    protected void onActivityResult(int requestCode, int resultCode, Intent data) {
        if (requestCode == REQ_FILE) {
            if (filePathCallback == null) {
                super.onActivityResult(requestCode, resultCode, data);
                return;
            }
            Uri[] result = null;
            if (resultCode == Activity.RESULT_OK && data != null) {
                try {
                    result = WebChromeClient.FileChooserParams.parseResult(resultCode, data);
                } catch (Exception ignored) {
                    result = null;
                }
                if (result == null || result.length == 0) {
                    Uri single = data.getData();
                    if (single != null) result = new Uri[]{single};
                }
            }
            filePathCallback.onReceiveValue(result);
            filePathCallback = null;
            return;
        }
        super.onActivityResult(requestCode, resultCode, data);
    }

    @Override
    public void onBackPressed() {
        if (webView != null && webView.canGoBack()) {
            webView.goBack();
            return;
        }
        long now = SystemClock.elapsedRealtime();
        if (now - lastBackTime < 2000) {
            super.onBackPressed();
        } else {
            lastBackTime = now;
            Toast.makeText(this, "再按一次退出 HMD Launcher", Toast.LENGTH_SHORT).show();
        }
    }

    @Override
    protected void onDestroy() {
        try {
            if (webView != null) {
                webView.removeJavascriptInterface("AndroidHMD");
                webView.destroy();
            }
        } catch (Exception ignored) { /* ignore */ }
        webView = null;
        super.onDestroy();
    }

    private void openExternalUrl(String raw) {
        try {
            Uri u = Uri.parse(raw);
            String scheme = String.valueOf(u.getScheme()).toLowerCase(Locale.ROOT);
            if (!scheme.equals("http") && !scheme.equals("https")) return;
            Intent intent = new Intent(Intent.ACTION_VIEW, u);
            startActivity(intent);
        } catch (Exception e) {
            Toast.makeText(this, "无法打开链接", Toast.LENGTH_SHORT).show();
        }
    }

    private void runOnUi(Runnable r) {
        runOnUiThread(() -> {
            try { r.run(); } catch (Exception ignored) { /* ignore */ }
        });
    }

    private void evalJs(String js) {
        final WebView wv = webView;
        if (wv == null) return;
        runOnUi(() -> {
            try {
                if (webView != null) webView.evaluateJavascript(js, null);
            } catch (Exception ignored) { /* ignore */ }
        });
    }

    private void deliverCallback(String id, JSONObject payload) {
        evalJs("window.__hmdCallback(" + JSONObject.quote(id) + "," + payload.toString() + ")");
    }

    private void deliverProgress(String id, long received, long total, long speed, String phase) {
        evalJs("window.__hmdDownloadProgress(" + JSONObject.quote(id) + "," + received + "," + total + "," + speed + "," + JSONObject.quote(phase) + ")");
    }

    /* ============================================================
     * HTTP helpers
     * ============================================================ */
    private static class HttpResult {
        HttpURLConnection conn;
        int status;
        String url;
    }

    private static boolean isRedirect(int code) {
        return code == 301 || code == 302 || code == 303 || code == 307 || code == 308;
    }

    private static HttpResult httpFollow(String method, String urlStr, JSONObject headers, byte[] body, int connectMs, int readMs) throws IOException {
        String curMethod = method == null ? "GET" : method.toUpperCase(Locale.ROOT);
        String curUrl = urlStr;
        byte[] curBody = body;
        for (int redirects = 0; ; redirects++) {
            URL u;
            try {
                u = new URL(curUrl);
            } catch (Exception e) {
                throw new IOException("无效链接");
            }
            String protocol = u.getProtocol().toLowerCase(Locale.ROOT);
            if (!protocol.equals("http") && !protocol.equals("https")) throw new IOException("仅支持 http/https 地址");
            HttpURLConnection c = (HttpURLConnection) u.openConnection();
            c.setInstanceFollowRedirects(false);
            c.setConnectTimeout(connectMs);
            c.setReadTimeout(readMs);
            c.setUseCaches(false);
            c.setRequestMethod(curMethod);
            c.setRequestProperty("User-Agent", UA);
            c.setRequestProperty("Accept-Encoding", "identity");
            if (headers != null) {
                Iterator<String> it = headers.keys();
                while (it.hasNext()) {
                    String key = it.next();
                    String val = headers.optString(key, null);
                    if (key == null || val == null) continue;
                    if (key.equalsIgnoreCase("User-Agent")) {
                        try { c.setRequestProperty("User-Agent", val); } catch (Exception ignored) { /* ignore */ }
                        continue;
                    }
                    try { c.setRequestProperty(key, val); } catch (Exception ignored) { /* ignore restricted header */ }
                }
            }
            if (curBody != null && !curMethod.equals("GET") && !curMethod.equals("HEAD")) {
                c.setDoOutput(true);
                c.setFixedLengthStreamingMode(curBody.length);
                try (OutputStream os = c.getOutputStream()) {
                    os.write(curBody);
                }
            }
            int code;
            try {
                code = c.getResponseCode();
            } catch (IOException e) {
                c.disconnect();
                throw e;
            }
            if (isRedirect(code) && redirects < 8) {
                String location = c.getHeaderField("Location");
                if (location != null && !location.isEmpty()) {
                    String next;
                    try {
                        next = new URL(u, location).toString();
                    } catch (Exception e) {
                        c.disconnect();
                        throw new IOException("重定向地址无效");
                    }
                    if (code == 303 || ((code == 301 || code == 302) && curMethod.equals("POST"))) {
                        curMethod = "GET";
                        curBody = null;
                    }
                    c.disconnect();
                    curUrl = next;
                    continue;
                }
            }
            if (isRedirect(code) && redirects >= 8) {
                c.disconnect();
                throw new IOException("重定向次数过多");
            }
            HttpResult r = new HttpResult();
            r.conn = c;
            r.status = code;
            r.url = curUrl;
            return r;
        }
    }

    private static byte[] readUpTo(InputStream in, int maxBytes, boolean[] overflow) throws IOException {
        if (in == null) return new byte[0];
        ByteArrayOutputStream bos = new ByteArrayOutputStream();
        byte[] buf = new byte[16384];
        int n;
        int total = 0;
        while ((n = in.read(buf)) != -1) {
            total += n;
            if (total > maxBytes) {
                if (overflow != null) overflow[0] = true;
                bos.write(buf, 0, Math.max(0, n - (total - maxBytes)));
                break;
            }
            bos.write(buf, 0, n);
        }
        return bos.toByteArray();
    }

    private static String errorSnippet(HttpURLConnection c) {
        try {
            InputStream es = c.getErrorStream();
            if (es == null) return "";
            byte[] b = readUpTo(es, 400, null);
            es.close();
            return new String(b, StandardCharsets.UTF_8).replaceAll("\\s+", " ").trim();
        } catch (Exception e) {
            return "";
        }
    }

    private JSONObject doHttpText(String method, String url, JSONObject headers, String body, int timeoutMs) {
        JSONObject out = new JSONObject();
        HttpURLConnection conn = null;
        try {
            byte[] reqBody = body == null ? null : body.getBytes(StandardCharsets.UTF_8);
            HttpResult r = httpFollow(method, url, headers, reqBody, Math.min(timeoutMs, 25000), Math.min(timeoutMs, 35000));
            conn = r.conn;
            InputStream is = r.status >= 400 ? conn.getErrorStream() : conn.getInputStream();
            boolean[] overflow = new boolean[]{false};
            byte[] data = readUpTo(is, MAX_TEXT_BYTES, overflow);
            if (is != null) is.close();
            if (overflow[0]) {
                out.put("ok", false);
                out.put("status", r.status);
                out.put("text", "");
                out.put("error", "响应内容过大");
                return out;
            }
            boolean ok = r.status >= 200 && r.status < 300;
            out.put("ok", ok);
            out.put("status", r.status);
            out.put("text", new String(data, StandardCharsets.UTF_8));
            out.put("error", ok ? "" : "HTTP " + r.status);
            return out;
        } catch (Exception e) {
            try {
                out.put("ok", false);
                out.put("status", 0);
                out.put("text", "");
                out.put("error", friendlyNetError(e));
            } catch (Exception ignored) { /* ignore */ }
            return out;
        } finally {
            if (conn != null) conn.disconnect();
        }
    }

    private JSONObject doHttpBinary(String url) {
        JSONObject out = new JSONObject();
        HttpURLConnection conn = null;
        try {
            HttpResult r = httpFollow("GET", url, null, null, 20000, 30000);
            conn = r.conn;
            if (r.status < 200 || r.status >= 300) {
                out.put("ok", false);
                out.put("status", r.status);
                out.put("base64", "");
                out.put("error", "HTTP " + r.status);
                return out;
            }
            InputStream is = conn.getInputStream();
            boolean[] overflow = new boolean[]{false};
            byte[] data = readUpTo(is, MAX_BINARY_BYTES, overflow);
            is.close();
            if (overflow[0]) {
                out.put("ok", false);
                out.put("status", r.status);
                out.put("base64", "");
                out.put("error", "文件过大");
                return out;
            }
            out.put("ok", true);
            out.put("status", r.status);
            out.put("base64", Base64.encodeToString(data, Base64.NO_WRAP));
            out.put("error", "");
            return out;
        } catch (Exception e) {
            try {
                out.put("ok", false);
                out.put("status", 0);
                out.put("base64", "");
                out.put("error", friendlyNetError(e));
            } catch (Exception ignored) { /* ignore */ }
            return out;
        } finally {
            if (conn != null) conn.disconnect();
        }
    }

    private JSONObject doProbe(String url) {
        JSONObject out = new JSONObject();
        HttpURLConnection conn = null;
        long t0 = SystemClock.elapsedRealtime();
        try {
            HttpResult r = httpFollow("GET", url, null, null, 12000, 12000);
            conn = r.conn;
            long firstMs = Math.max(1, SystemClock.elapsedRealtime() - t0);
            if (r.status < 200 || r.status >= 300) {
                out.put("ok", false);
                out.put("status", r.status);
                out.put("latencyMs", firstMs);
                out.put("bytesPerSec", 0);
                out.put("bytes", 0);
                out.put("error", "HTTP " + r.status);
                return out;
            }
            InputStream is = conn.getInputStream();
            byte[] buf = new byte[16384];
            long bytes = 0;
            long deadline = SystemClock.elapsedRealtime() + 6000;
            int n;
            while ((n = is.read(buf)) != -1) {
                bytes += n;
                if (bytes >= MAX_PROBE_BYTES || SystemClock.elapsedRealtime() > deadline) break;
            }
            is.close();
            long totalMs = Math.max(1, SystemClock.elapsedRealtime() - t0);
            out.put("ok", true);
            out.put("status", r.status);
            out.put("latencyMs", firstMs);
            out.put("bytesPerSec", Math.round(bytes / (totalMs / 1000.0)));
            out.put("bytes", bytes);
            out.put("error", "");
            return out;
        } catch (Exception e) {
            try {
                out.put("ok", false);
                out.put("status", 0);
                out.put("latencyMs", 0);
                out.put("bytesPerSec", 0);
                out.put("bytes", 0);
                out.put("error", friendlyNetError(e));
            } catch (Exception ignored) { /* ignore */ }
            return out;
        } finally {
            if (conn != null) conn.disconnect();
        }
    }

    private static String friendlyNetError(Exception e) {
        String msg = e.getMessage();
        if (msg == null || msg.isEmpty()) msg = e.getClass().getSimpleName();
        if (e instanceof java.net.SocketTimeoutException) return "请求超时";
        if (e instanceof java.net.UnknownHostException) return "无法解析域名（网络不可用？）";
        return msg;
    }

    /* ============================================================
     * Downloader (MediaStore on Android 10+, public Downloads file on 8/9)
     * ============================================================ */
    private static String sanitizeFileName(String raw) {
        String name = raw == null ? "" : raw.trim();
        name = name.replaceAll("[\\\\/:*?\"<>|\\x00-\\x1f]", "_");
        name = name.replaceAll("^\\.+", "");
        if (name.isEmpty()) name = "download.bin";
        if (name.length() > 160) {
            String ext = "";
            int dot = name.lastIndexOf('.');
            if (dot > 0 && name.length() - dot <= 16) ext = name.substring(dot);
            name = name.substring(0, 160 - ext.length()) + ext;
        }
        return name;
    }

    private static String sanitizeSubdir(String raw) {
        if (raw == null) return "";
        String s = raw.trim().toLowerCase(Locale.ROOT);
        if (s.equals("launcher") || s.equals("game") || s.equals("hmods") || s.equals("releases")) return s;
        return "";
    }

    private static String mimeFor(String name) {
        String n = name.toLowerCase(Locale.ROOT);
        if (n.endsWith(".zip")) return "application/zip";
        if (n.endsWith(".apk")) return "application/vnd.android.package-archive";
        if (n.endsWith(".jar")) return "application/java-archive";
        if (n.endsWith(".json")) return "application/json";
        if (n.endsWith(".png")) return "image/png";
        return "application/octet-stream";
    }

    private static String toHex(byte[] data) {
        StringBuilder sb = new StringBuilder(data.length * 2);
        for (byte b : data) sb.append(String.format(Locale.ROOT, "%02x", b & 0xff));
        return sb.toString();
    }

    private class DownloadTarget {
        boolean mediaStore;
        Uri uri;
        File tmp;
        File dest;
        OutputStream out;
        String displayName;
        String subdir;
    }

    private DownloadTarget createTarget(String safeName, String sub) throws IOException {
        DownloadTarget t = new DownloadTarget();
        t.subdir = sub;
        t.displayName = safeName;
        if (Build.VERSION.SDK_INT >= 29) {
            ContentResolver resolver = getContentResolver();
            ContentValues v = new ContentValues();
            v.put(MediaStore.Downloads.DISPLAY_NAME, safeName);
            v.put(MediaStore.Downloads.MIME_TYPE, mimeFor(safeName));
            String rel = "Download/HMDLauncher" + (sub.isEmpty() ? "" : "/" + sub);
            v.put(MediaStore.Downloads.RELATIVE_PATH, rel);
            v.put(MediaStore.Downloads.IS_PENDING, 1);
            Uri uri = resolver.insert(MediaStore.Downloads.EXTERNAL_CONTENT_URI, v);
            if (uri == null) throw new IOException("系统下载目录不可写");
            OutputStream os = resolver.openOutputStream(uri);
            if (os == null) {
                try { resolver.delete(uri, null, null); } catch (Exception ignored) { /* ignore */ }
                throw new IOException("无法打开下载文件");
            }
            t.mediaStore = true;
            t.uri = uri;
            t.out = os;
            return t;
        }
        if (checkSelfPermission(Manifest.permission.WRITE_EXTERNAL_STORAGE) != PackageManager.PERMISSION_GRANTED) {
            throw new IOException("需要存储权限才能保存到 Download/HMDLauncher，请同意权限后重试");
        }
        File base = Environment.getExternalStoragePublicDirectory(Environment.DIRECTORY_DOWNLOADS);
        File dir = new File(base, "HMDLauncher" + (sub.isEmpty() ? "" : File.separator + sub));
        if (!dir.exists() && !dir.mkdirs()) throw new IOException("无法创建下载目录：" + dir.getAbsolutePath());
        t.tmp = new File(dir, safeName + ".part");
        t.dest = new File(dir, safeName);
        t.out = new FileOutputStream(t.tmp);
        return t;
    }

    private void cleanupTarget(DownloadTarget t) {
        if (t == null) return;
        try { if (t.out != null) t.out.close(); } catch (Exception ignored) { /* ignore */ }
        try {
            if (t.mediaStore && t.uri != null) getContentResolver().delete(t.uri, null, null);
            else if (t.tmp != null) {
                //noinspection ResultOfMethodCallIgnored
                t.tmp.delete();
            }
        } catch (Exception ignored) { /* ignore */ }
    }

    private String commitTarget(DownloadTarget t) throws IOException {
        if (t.out != null) {
            t.out.flush();
            t.out.close();
            t.out = null;
        }
        if (t.mediaStore) {
            ContentValues v = new ContentValues();
            v.put(MediaStore.Downloads.IS_PENDING, 0);
            getContentResolver().update(t.uri, v, null, null);
            String actualName = t.displayName;
            try (android.database.Cursor c = getContentResolver().query(t.uri, new String[]{MediaStore.Downloads.DISPLAY_NAME}, null, null, null)) {
                if (c != null && c.moveToFirst()) {
                    String nm = c.getString(0);
                    if (nm != null && !nm.isEmpty()) actualName = nm;
                }
            } catch (Exception ignored) { /* ignore */ }
            String folder = "Download/HMDLauncher" + (t.subdir.isEmpty() ? "" : "/" + t.subdir);
            return folder + "/" + actualName;
        }
        if (t.dest.exists()) {
            //noinspection ResultOfMethodCallIgnored
            t.dest.delete();
        }
        if (!t.tmp.renameTo(t.dest)) {
            //noinspection ResultOfMethodCallIgnored
            t.tmp.delete();
            throw new IOException("无法写入下载文件");
        }
        return "Download/HMDLauncher" + (t.subdir.isEmpty() ? "" : "/" + t.subdir) + "/" + t.displayName;
    }

    private void startDownload(final String id, final String urlStr, final String fileName, final String shaRaw, final String subdirRaw) {
        new Thread(() -> {
            DownloadTarget target = null;
            JSONObject out = new JSONObject();
            try {
                String url = urlStr == null ? "" : urlStr.trim();
                String lower = url.toLowerCase(Locale.ROOT);
                if (!lower.startsWith("http://") && !lower.startsWith("https://")) throw new IOException("仅支持 http/https 下载链接");
                String safeName = sanitizeFileName(fileName);
                String sub = sanitizeSubdir(subdirRaw);
                String expected = shaRaw == null ? "" : shaRaw.trim().toLowerCase(Locale.ROOT);
                if (!expected.matches("[a-f0-9]{64}")) expected = "";

                target = createTarget(safeName, sub);
                HttpResult r = httpFollow("GET", url, null, null, 25000, 45000);
                HttpURLConnection conn = r.conn;
                if (r.status != 200) {
                    String snip = errorSnippet(conn);
                    conn.disconnect();
                    throw new IOException("HTTP " + r.status + (snip.isEmpty() ? "" : "：" + snip));
                }
                long total = conn.getContentLengthLong();
                if (total < 0) total = 0;
                long startMs = SystemClock.elapsedRealtime();
                long lastEmit = 0;
                long received = 0;
                MessageDigest md = MessageDigest.getInstance("SHA-256");
                InputStream in = conn.getInputStream();
                byte[] buf = new byte[65536];
                int n;
                while ((n = in.read(buf)) != -1) {
                    target.out.write(buf, 0, n);
                    md.update(buf, 0, n);
                    received += n;
                    long now = SystemClock.elapsedRealtime();
                    if (now - lastEmit >= 180 || (total > 0 && received >= total)) {
                        lastEmit = now;
                        long elapsed = Math.max(50, now - startMs);
                        long speed = Math.round(received * 1000.0 / elapsed);
                        deliverProgress(id, received, total, speed, "download");
                    }
                }
                in.close();
                conn.disconnect();
                deliverProgress(id, received, total, 0, "verify");

                String actualSha = toHex(md.digest());
                if (!expected.isEmpty() && !expected.equals(actualSha)) {
                    cleanupTarget(target);
                    target = null;
                    throw new IOException("SHA-256 校验失败（期望 " + expected.substring(0, 16) + "…，实际 " + actualSha.substring(0, 16) + "…），文件可能被镜像篡改或下载不完整");
                }
                String location = commitTarget(target);
                target = null;
                out.put("ok", true);
                out.put("path", location);
                out.put("bytes", received);
                out.put("verified", !expected.isEmpty());
                out.put("message", (expected.isEmpty() ? "下载完成：" : "下载完成并已校验 SHA-256：") + location);
            } catch (Exception e) {
                if (target != null) cleanupTarget(target);
                try {
                    out = new JSONObject();
                    out.put("ok", false);
                    out.put("error", friendlyNetError(e));
                } catch (Exception ignored) { /* ignore */ }
            }
            deliverCallback(id, out);
        }, "hmd-download").start();
    }

    /* ============================================================
     * JavaScript bridge exposed as window.AndroidHMD
     * ============================================================ */
    private class AndroidBridge {
        @JavascriptInterface
        public String deviceInfo() {
            JSONObject o = new JSONObject();
            try {
                String arch = "arm64";
                String[] abis = Build.SUPPORTED_ABIS;
                if (abis != null && abis.length > 0) {
                    String a = abis[0];
                    if (a.startsWith("arm64")) arch = "arm64";
                    else if (a.startsWith("armeabi")) arch = "arm";
                    else if (a.contains("x86_64")) arch = "x64";
                    else if (a.contains("x86")) arch = "x86";
                    else arch = a;
                }
                o.put("model", (Build.MANUFACTURER == null ? "" : Build.MANUFACTURER) + " " + Build.MODEL);
                o.put("arch", arch);
                o.put("sdk", Build.VERSION.SDK_INT);
                o.put("brand", Build.BRAND == null ? "" : Build.BRAND);
            } catch (Exception ignored) { /* ignore */ }
            return o.toString();
        }

        @JavascriptInterface
        public void http(final String id, final String method, final String url, final String headersJson, final String body) {
            new Thread(() -> {
                JSONObject headers = null;
                try {
                    if (headersJson != null && !headersJson.trim().isEmpty()) headers = new JSONObject(headersJson);
                } catch (Exception ignored) { /* ignore bad headers */ }
                JSONObject res = doHttpText(method, url, headers, body == null || body.isEmpty() ? null : body, 30000);
                deliverCallback(id, res);
            }, "hmd-http").start();
        }

        @JavascriptInterface
        public void httpBinary(final String id, final String url) {
            new Thread(() -> {
                JSONObject res = doHttpBinary(url);
                deliverCallback(id, res);
            }, "hmd-http-bin").start();
        }

        @JavascriptInterface
        public void probe(final String id, final String url) {
            new Thread(() -> {
                JSONObject res = doProbe(url);
                deliverCallback(id, res);
            }, "hmd-probe").start();
        }

        @JavascriptInterface
        public void downloadAsync(final String id, final String url, final String fileName, final String sha256, final String subdir) {
            startDownload(id, url, fileName, sha256, subdir);
        }

        @JavascriptInterface
        public String launchGame(String payloadJson) {
            JSONObject o = new JSONObject();
            try {
                o.put("ok", false);
                o.put("error", "Horizon 官方目前仅支持 Windows、macOS 与 Linux，尚未发布 Android 客户端。本 Android 版用于账户、3D 皮肤预览、hmod 下载与往期版本管理，请把下载的文件传到电脑运行 Horizon。");
            } catch (Exception ignored) { /* ignore */ }
            return o.toString();
        }

        @JavascriptInterface
        public void openExternal(final String url) {
            runOnUi(() -> openExternalUrl(url));
        }
    }
}