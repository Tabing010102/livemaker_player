param(
    [string] $BaseRoute = (Join-Path $PSScriptRoot 'routes/sample-normal.json'),
    [Parameter(Mandatory)] [string] $OutputDirectory
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
New-Item -ItemType Directory -Force $OutputDirectory | Out-Null
foreach ($ending in 'normal', 'true', 'corrupt', 'sacrifice') {
    $route = Get-Content $BaseRoute -Raw -Encoding utf8 | ConvertFrom-Json -AsHashtable
    $route.name = "sample-$ending-from-fresh-status"
    $branch = @($route.steps.id).IndexOf('ending-branch')
    if ($branch -lt 0) { throw 'Missing ending-branch checkpoint.' }
    $route.steps = @($route.steps[0..$branch])
    $flag = switch ($ending) { 'normal' { 50 }; 'true' { 51 }; 'corrupt' { 52 }; 'sacrifice' { 53 } }
    $choice = switch ($ending) {
        'normal' { '答えられない' }
        'true' { '自分がデメアになる(要聖性90)' }
        default { '拒否して戦う(要聖性40以下)' }
    }
    $route.steps += @(
        @{ id = 'ending-choice'; select = $choice },
        @{ id = 'ending-unlocked'; action = 'wait'; when = @{ variables = @(@{ name = 'シーン回想A'; indices = @($flag); min = 1 }) }; slot = 21 },
        @{ id = 'return-title'; select = '周回しないでタイトルに戻る'; pattern = $true },
        @{ id = 'confirm-title'; select = 'タイトルに戻る' },
        @{ id = 'ending-title'; action = 'stop'; when = @{ script = '00000001.lsb'; text = 'スタート' }; slot = 22 }
    )
    if ($ending -eq 'true') {
        $at = @($route.steps.id).IndexOf('final-shop')
        $service = @(
            @{ id = 'temple-service'; select = '09'; when = @{ menuSource = 'グラフィック\マップ\0004町AD聖都パラント.lpm' } },
            @{ id = 'start-service'; select = '奉仕活動' },
            @{ id = 'finish-service'; select = 'キャンセル'; when = @{ variables = @(@{ name = '聖性'; min = 90 }) }; slot = 24 },
            @{ id = 'leave-service'; select = '移動(右クリック)' }
        )
        $route.steps = @($route.steps[0..($at - 1)]) + $service + @($route.steps[$at..($route.steps.Count - 1)])
        $route.rules = @(
            @{ id = 'service-rest-cancel'; select = 'キャンセル'; when = @{ script = '00001A7D.lsb'; variables = @(@{ name = '日毎変数'; indices = @(9); min = 20 }) } },
            @{ id = 'service-rest-leave'; select = '移動(右クリック)'; when = @{ script = '00001A7D.lsb'; variables = @(@{ name = '日毎変数'; indices = @(9); min = 20 }) } },
            @{ id = 'service-rest-inn'; select = '04'; when = @{ menuSource = 'グラフィック\マップ\0004町AD聖都パラント.lpm'; variables = @(@{ name = '聖性'; max = 89 }, @{ name = '日毎変数'; indices = @(9); min = 20 }) } },
            @{ id = 'service-rest'; select = '^休憩する'; pattern = $true; when = @{ script = '00000E8D.lsb'; variables = @(@{ name = '聖性'; max = 89 }, @{ name = '日毎変数'; indices = @(9); min = 20 }) } },
            @{ id = 'service-next-day'; select = '09'; when = @{ menuSource = 'グラフィック\マップ\0004町AD聖都パラント.lpm'; variables = @(@{ name = '聖性'; max = 89 }, @{ name = '日毎変数'; indices = @(9); max = 19 }) } },
            @{ id = 'service-education'; select = '教育(知性)'; when = @{ script = '00001A7D.lsb' } },
            @{ id = 'service-repeat'; select = '奉仕活動'; when = @{ script = '00001A7D.lsb' } },
            @{ id = 'boss-awakening'; select = '戦いを続ける(要聖性60)'; when = @{ script = '00002FC3.lsb'; variables = @(@{ name = '聖性'; min = 60 }) } }
        ) + @($route.rules)
    }
    if ($ending -eq 'sacrifice') {
        $route.rules = @(@{ id = 'yield-to-rin'; select = '-　 防御 　-'; when = @{ script = '000030CF.lsb'; variables = @(@{ name = '敵名前'; value = '供犠姫リィン' }) } }) + @($route.rules)
    }
    if ($ending -eq 'corrupt') {
        $route.watches += @(101, 105, 120 | ForEach-Object { @{ name = 'アイテム設定'; indices = @(0, $_) } })
        foreach ($rule in $route.rules | Where-Object { $_.id -in @('healing-items', 'use-herb') }) {
            ($rule.when.variables | Where-Object name -eq 'HP割合').max = 95
        }
        $buyAt = @($route.steps.id).IndexOf('final-close-buy')
        $picks = @(1..5 | ForEach-Object { @{ id = "buy-pick-$_"; select = '盗賊のピック'; pattern = $true } }) +
            @(1..10 | ForEach-Object { @{ id = "buy-extra-herb-$_"; select = '薬草'; pattern = $true } })
        $route.steps = @($route.steps[0..($buyAt - 1)]) + $picks + @($route.steps[$buyAt..($route.steps.Count - 1)])
        $at = @($route.steps.id).IndexOf('temple-friend')
        $training = @(
            @{ id = 'ice-room-door'; select = '07'; when = @{ menuSource = 'グラフィック\マップ\1014迷宮AN精霊神殿・内部.lpm' } },
            @{ id = 'ice-room'; select = '08'; when = @{ menuSource = 'グラフィック\マップ\1014迷宮AN精霊神殿・内部.lpm' } },
            @{ id = 'ice-training'; select = '攻撃する' },
            @{ id = 'ice-learned'; action = 'wait'; when = @{ variables = @(@{ name = '習得スキル'; indices = @(17); min = 1 }) }; slot = 25 },
            @{ id = 'mage-elixir'; action = 'wait'; when = @{ variables = @(@{ name = 'アイテム設定'; indices = @(0, 105); min = 1 }) }; slot = 26 },
            @{ id = 'cult-hallway'; select = '06'; when = @{ menuSource = 'グラフィック\マップ\1014迷宮AN精霊神殿・内部.lpm' } },
            @{ id = 'cult-entry'; select = '01'; when = @{ menuSource = 'グラフィック\マップ\1014迷宮AN精霊神殿・内部.lpm' } },
            @{ id = 'cult-room'; select = '03'; when = @{ menuSource = 'グラフィック\マップ\1014迷宮AN精霊神殿・内部.lpm' } },
            @{ id = 'cult-attack'; select = '攻撃する' },
            @{ id = 'cult-elixir'; action = 'wait'; when = @{ variables = @(@{ name = 'アイテム設定'; indices = @(0, 105); min = 2 }) }; slot = 27 }
        )
        $route.steps = @($route.steps[0..($at - 1)]) + $training + @($route.steps[$at..($route.steps.Count - 1)])
        $route.rules = @(
            @{ id = 'unlock-ice-room'; select = '^開ける'; pattern = $true; when = @{ script = '000013C5.lsb'; variables = @(@{ name = 'アイテム設定'; indices = @(0, 120); min = 1 }) } },
            @{ id = 'cult-inspect'; select = '死体を調べる'; when = @{ script = '00002EA6.lsb' } },
            @{ id = 'cult-retry'; select = '03'; when = @{ menuSource = 'グラフィック\マップ\1014迷宮AN精霊神殿・内部.lpm'; variables = @(@{ name = 'アイテム設定'; indices = @(0, 105); value = '1' }) } },
            @{ id = 'retry-ice-room'; select = '08'; when = @{ menuSource = 'グラフィック\マップ\1014迷宮AN精霊神殿・内部.lpm'; variables = @(@{ name = 'アイテム設定'; indices = @(0, 105); max = 0 }) } },
            @{ id = 'retry-ice-door'; select = '07'; when = @{ menuSource = 'グラフィック\マップ\1014迷宮AN精霊神殿・内部.lpm'; variables = @(@{ name = 'アイテム設定'; indices = @(0, 105); max = 0 }) } },
            @{ id = 'retry-ice-training'; select = '攻撃する'; when = @{ script = '00002EA6.lsb'; variables = @(@{ name = 'アイテム設定'; indices = @(0, 105); max = 1 }) } },
            @{ id = 'learn-ice-defend'; select = '-　 防御 　-'; when = @{ script = '00002EA6.lsb'; variables = @(@{ name = '敵名前'; value = 'デーモンメイジ' }, @{ name = '習得スキル'; indices = @(17); max = 0 }) } },
            @{ id = 'rin-bone-menu'; select = '- アイテム -'; when = @{ script = '000030CF.lsb'; variables = @(@{ name = '敵名前'; value = '供犠姫リィン' }, @{ name = 'アイテム設定'; indices = @(0, 141); min = 1 }) } },
            @{ id = 'rin-bone'; select = '^闇王の骨'; pattern = $true; when = @{ script = '000030CF.lsb' } },
            @{ id = 'rin-emergency-menu'; select = '- アイテム -'; when = @{ script = '000030CF.lsb'; variables = @(@{ name = '敵名前'; value = '供犠姫リィン' }, @{ name = 'アイテム設定'; indices = @(0, 105); min = 1 }, @{ name = 'HP割合'; indices = @(0); max = 60 }) } },
            @{ id = 'rin-emergency-elixir'; select = '^エリクサー'; pattern = $true; when = @{ script = '000030CF.lsb'; variables = @(@{ name = 'HP割合'; indices = @(0); max = 60 }) } },
            @{ id = 'rin-elixir-menu'; select = '- アイテム -'; when = @{ script = '000030CF.lsb'; variables = @(@{ name = '敵名前'; value = '供犠姫リィン' }, @{ name = 'アイテム設定'; indices = @(0, 105); min = 1 }, @{ name = 'MP'; max = 4 }) } },
            @{ id = 'rin-elixir'; select = '^エリクサー'; pattern = $true; when = @{ script = '000030CF.lsb'; variables = @(@{ name = 'MP'; max = 4 }) } },
            @{ id = 'rin-herb-menu'; select = '- アイテム -'; when = @{ script = '000030CF.lsb'; variables = @(@{ name = '敵名前'; value = '供犠姫リィン' }, @{ name = 'アイテム設定'; indices = @(0, 101); min = 1 }, @{ name = 'HP割合'; indices = @(0); max = 90 }) } },
            @{ id = 'rin-luck'; select = 'ＬＵＫ消費'; when = @{ script = '000030CF.lsb'; variables = @(@{ name = '敵名前'; value = '供犠姫リィン' }) } },
            @{ id = 'rin-heal-menu'; select = '-  スキル  -'; when = @{ script = '000030CF.lsb'; variables = @(@{ name = '敵名前'; value = '供犠姫リィン' }, @{ name = 'MP'; min = 2 }, @{ name = 'HP割合'; indices = @(0); max = 90 }, @{ name = '主人公状態'; indices = @(2); max = 19 }) } },
            @{ id = 'rin-ice-menu'; select = '-  スキル  -'; when = @{ script = '000030CF.lsb'; variables = @(@{ name = '敵名前'; value = '供犠姫リィン' }, @{ name = 'MP'; min = 5 }, @{ name = '主人公状態'; indices = @(2); max = 19 }) } },
            @{ id = 'rin-ice'; select = '^■アイスエッジ'; pattern = $true; when = @{ script = '000030CF.lsb'; variables = @(@{ name = 'HP割合'; indices = @(0); min = 90 }) } },
            @{ id = 'rin-attack'; select = 'オート攻撃'; when = @{ script = '000030CF.lsb'; variables = @(@{ name = '敵名前'; value = '供犠姫リィン' }) } }
        ) + @($route.rules)
    }
    $route | ConvertTo-Json -Depth 30 | Set-Content (Join-Path $OutputDirectory "sample-$ending.json") -Encoding utf8
}
