param(
    [ValidateSet(
        'status',
        'validate',
        'build',
        'open',
        'commands',
        'compact-road-build',
        'compact-road-validate',
        'compact-road-open',
        'game-db-import',
        'game-db-export',
        'game-db-validate',
        'game-db-open',
        'reveal-scene-player',
        'sync-stage-parallax')]
    [string]$Action = 'status'
)

$ErrorActionPreference = 'Stop'
$projectRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$unityCli = (Get-Command unity -ErrorAction Stop).Source

$cliArguments = switch ($Action) {
    'status' {
        @('--format', 'json', 'command', '--project-path', $projectRoot, 'prototype_status')
    }
    'validate' {
        @('--format', 'json', 'command', '--project-path', $projectRoot, 'prototype_validate')
    }
    'build' {
        @('--format', 'json', 'command', '--project-path', $projectRoot, 'prototype_build_windows', '--confirm', 'true')
    }
    'open' {
        @('open', $projectRoot, '--editor-version', '6000.3.15f1')
    }
    'commands' {
        @('command', '--project-path', $projectRoot)
    }
    'compact-road-build' {
        @('--format', 'json', 'command', '--project-path', $projectRoot, 'prototype_build_compact_road_tiles')
    }
    'compact-road-validate' {
        @('--format', 'json', 'command', '--project-path', $projectRoot, 'prototype_validate_compact_road_tiles')
    }
    'compact-road-open' {
        @('--format', 'json', 'command', '--project-path', $projectRoot, 'prototype_open_compact_road_palette')
    }
    'game-db-import' {
        @('--format', 'json', 'command', '--project-path', $projectRoot, 'prototype_game_db_import')
    }
    'game-db-export' {
        @('--format', 'json', 'command', '--project-path', $projectRoot, 'prototype_game_db_export')
    }
    'game-db-validate' {
        @('--format', 'json', 'command', '--project-path', $projectRoot, 'prototype_game_db_validate')
    }
    'game-db-open' {
        @('--format', 'json', 'command', '--project-path', $projectRoot, 'prototype_game_db_open')
    }
    'reveal-scene-player' {
        @('--format', 'json', 'command', '--project-path', $projectRoot, 'prototype_reveal_scene_player')
    }
    'sync-stage-parallax' {
        @('--format', 'json', 'command', '--project-path', $projectRoot, 'prototype_sync_stage_parallax')
    }
}

& $unityCli @cliArguments
$cliExitCode = $LASTEXITCODE
if ($cliExitCode -ne 0) {
    exit $cliExitCode
}
