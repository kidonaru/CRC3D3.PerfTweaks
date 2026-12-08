<#
.SYNOPSIS
    リリース用スクリプトのリポジトリ固有の設定。common.ps1 が読み込む。
    tools\release\ の他のファイルは 4 リポジトリで同じ内容にし、違いはこのファイルだけに置く。
#>

# zip 名・配備フォルダ名・DLL 名に使う
$PluginName = 'CRC3D3.PerfTweaks'
# リポジトリ直下からの相対パス
$ProjectFile = 'CRC3D3.PerfTweaks.csproj'
# テストが無いリポジトリでは $null
$TestProject = 'tests\CRC3D3.PerfTweaks.Tests'
# バージョンを持つファイル。Pattern はバージョン文字列そのものだけに一致させる (前後は先読み・後読みで指定する)
$VersionFiles = @(
    @{ Path = 'CRC3D3.PerfTweaks.csproj'; Pattern = '(?<=<Version>)[\d.]+(?=</Version>)' }
)
# zip のルートに置く文書 (リポジトリ直下からの相対パス)
$RootFiles = @('README.md')
# zip に必ず入っているべきファイル (プラグインフォルダからの相対パス。DLL は常に確かめるので書かない)
$RequiredPaths = @(
    'Shaders\crcperftweaks'
)
# Release Note から張るドキュメントサイトのページ
$DocsUrl = 'https://kidonaru.github.io/CRC3D3.Docs/plugins/perf-tweaks'
