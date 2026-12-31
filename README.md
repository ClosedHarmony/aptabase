## Security analytics / 安全分析

The Security page groups client-reported `rasp_*` findings by severity, reason and session. Filter by platform, version or threat and expand a session for up to 12 distinct finding descriptions. `security_engine_health` is separate. Coverage uses all observed sessions in the selected date, country, OS and version. Failure and degradation rates use only sessions reporting engine health. States can overlap. The dashboard never accepts a client property as independent verification. Keep proofs and authorization decisions in the host backend.

After independent verification, an app-scoped OAuth service with `events:write` can post `security_device_proof` to `/api/v1/apps/{appId}/events`. Include the opaque `sessionId`, a unique `eventId`, timestamp, SDK metadata and `props.outcome` of `accepted` or `rejected`. Only the stored server source counts. Each outcome counts distinct sessions, and proof-only sessions do not change coverage. Aptabase authenticates the reporting service and cannot audit its verification policy. Keep credentials, challenges, keys and certificate chains out of events.

独立验证完成后，宿主服务可通过具有 `events:write` 权限的应用级 OAuth 凭据上报 `security_device_proof`，以 `props.outcome` 区分 `accepted` 与 `rejected`。同一会话可以有两种结果。仅有证明事件的会话不影响扫描覆盖率。公开客户端提交的同名事件不计入服务端统计。Aptabase 只认证上报服务，实际证明校验和业务授权由宿主负责。

安全页展示客户端自报的风险、趋势及会话关联。可按平台、版本和威胁筛选，展开会话查看检测原因。覆盖率按所选范围内有完整扫描的会话数除以全部观测会话数计算。失败率、降级率以有引擎状态报告的会话为分母，一个会话可能出现多种状态。未上报不能视为安全。客户端声明的验证结果不作为服务端证据。

<div align="center">
  <a href="https://github.com/aptabase/aptabase">
    <img src="https://aptabase.com/og.png" alt="Aptabase"/>
  </a>

  <h3 align="center">Aptabase</h3>

  <p align="center">
    Analytics for Apps.
    <br />
    Open Source. Privacy-First. Simple.
    <br />
    <br />
    <a href="https://aptabase.com"><strong>Learn more »</strong></a>
  </p>
</div>

# About the Project

[Aptabase](https://aptabase.com) is an open-source alternative to Firebase/Google Analytics, specifically built for Mobile, Desktop and Web apps.

📱 **Extensive list of SDK**: No matter what framework or language you use, we have an SDK for you. Swift, React Native, Flutter, Electron, Kotlin, and many others.

😇 **Privacy-First**: We prioritize user privacy and collect minimal usage data without using unique identifiers. Instead, we focus on monitoring sessions, complying fully with GDPR, CCPA, and PECR regulations.

🚀 **Simple**: Built-in and user-friendly dashboard for all your essential metrics, enabling you to gain insights effortlessly and grasp the dynamics of your apps.

💯 **Open-Source**: Our source code is 100% open source. There is nothing hidden. All the server code and SDKs are available for you to inspect and contribute to.

> [!TIP]
> Like what you see? Don't forget to give us a ⭐️ on GitHub!

# How to get started?

## Event ingestion contract

The compatible ingestion endpoints are `/api/v0/event` and `/api/v0/events`.
The current envelope accepts the legacy fields and optional `eventId`,
`eventVersion`, `source`, `consentState`, `installationId`, `accountId`, and
`systemProps.platform` fields. The server adds `received_at` and suppresses a
duplicate event ID for the same app for a bounded period.

Client App-Keys are public identifiers. They are not authentication secrets.
Ingestion validates the payload on the server, applies body, property, JSON
depth, rate, and buffer limits, rejects sensitive property names, and bounds
unknown-key and duplicate caches. Events that need a trusted source must be
created by a server-side integration instead of relying on a client App-Key.

## ☁️ Managed Cloud

The easiest and quickest way to get started. A fully managed service by the creators of Aptabase to help you get started in minutes. Forget about managing software updates and patches; we do it all for you!

[Try free now →](https://aptabase.com)

## 🏢 Self-Hosted

You can also host Aptabase on your servers. It's free, but you are responsible for maintenance and updates.

[Learn how →](https://github.com/aptabase/self-hosting).

## 🛠️ Contributing

We welcome contributions from everyone! If you want to contribute to Aptabase, please read the guide below to get started.

[Contributing →](./CONTRIBUTING.md).

# SDKs

We provide SDKs for the most popular frameworks and languages to make it easier to integrate them into your app.

- [Swift (Apple)](https://github.com/aptabase/aptabase-swift)
- [Android (Kotlin)](https://github.com/aptabase/aptabase-kotlin)
- [React Native](https://github.com/aptabase/aptabase-react-native)
- [Flutter](https://github.com/aptabase/aptabase_flutter)
- [Tauri](https://github.com/aptabase/tauri-plugin-aptabase)
- [NativeScript](https://github.com/nstudio/nativescript-plugins/tree/main/packages/nativescript-aptabase)
- [.NET MAUI](https://github.com/aptabase/aptabase-maui)
- [Electron](https://github.com/aptabase/aptabase-electron)
- [Web Apps](https://github.com/aptabase/aptabase-js)
- [Unreal Engine](https://github.com/aptabase/aptabase-unreal)
- [Unity Engine](https://github.com/aptabase/aptabase-unity)

🛠️ Don't see the SDK for your platform? You can build your own! Check out our guide on [how to build your own SDK](https://github.com/aptabase/aptabase/wiki/How-to-build-your-own-SDK).

# Need help?

- Find us on [Discord](https://discord.gg/d9d97unCUk) or [Twitter](https://twitter.com/aptabase)
- Open a GitHub issue or a discussion on this repo
- Shoot us an email [hi@aptabase.com](mailto:hi@aptabase.com)

## Live RASP integration test

On Windows x64 with PowerShell 7, Flutter and Docker running Linux containers, use `./tests/rasp-live.ps1 -FlutterSdk ../aptabase_flutter` with a checkout containing `test/rasp_live_test.dart`. Leave loopback port 3000 free. The script creates disposable PostgreSQL, ClickHouse, MailCatcher and Kestrel containers. A Windows DLL finding travels over HTTP through the normal background writer to authenticated Dashboard queries. The test also checks tenant and debug/release isolation. A separate test app seeds one million synthetic events and measures 20 authenticated health requests after one warmup. These are local endpoint timings including HTTP and authorization.

在 Windows x64 上准备 PowerShell 7、Flutter 和使用 Linux 容器的 Docker，确保本机 3000 端口空闲。运行 `./tests/rasp-live.ps1 -FlutterSdk ../aptabase_flutter`，参数指向包含 `test/rasp_live_test.dart` 的 SDK 仓库。脚本创建临时容器，验证 Windows 实库发现经 HTTP 和后台写入进入 Dashboard，并检查跨应用权限和调试版隔离。另一个测试应用写入百万条合成事件，预热一次后统计 20 次健康接口请求的耗时，包含本地 HTTP 和鉴权开销。

# Credits

Aptabase is highly inspired by [Plausible](https://github.com/plausible/analytics). If you're looking for privacy-friendly website analytics, go check them out. They're awesome! ❤️

# License

Aptabase is open-source under the [AGPLv3 license](./LICENSE). You can use it for free, but you must share any changes you make to the code.

The SDKs are open-source under the MIT license. Use it on your apps without any restrictions.
