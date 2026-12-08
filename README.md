# 超级调谐

《缺氧》的独立建筑模组。超级调谐仪和原版地质调谐仪共享科技，建造消耗 400 千克钢和 100 千克钻石。选择同一星球上的目标后，交付一次指定的材料。具备「实地研究」技能的复制人会到仪器上工作，研究完成即永久激活这个目标。

## 激活后怎么调

| 控件 | 用法 |
| --- | --- |
| 产量 | 按目标喷发时的每秒流量调整，最高 1000 倍。 |
| 喷发期 | 可设 1 秒至 1000 周期，最右侧为无限。 |
| 休眠期 | 左侧为 1000 周期，向右缩短。最左侧可设无限，最右侧为零。 |
| 立即喷发、立即休眠 | 从现在开始重计选中阶段。无限休眠时，点立即喷发会喷发一轮，再回到无限休眠。 |
| 恢复原版 | 恢复目标的天然流量和周期，保留已经付费的绑定。调整滑条或用手动按钮可以再次开始调谐。 |

无限喷发对应零休眠，无限休眠对应零喷发。退出联动状态时，另一根滑条恢复进入前的有限值。点击「目标」打开列表，双击可定位目标。定位后，屏幕左上角的原版临时按钮可以返回原视角。每个目标同时只绑定一台超级调谐仪。

原版间歇泉「效果」栏显示生效的每秒产量、计划平均产量和下次转换倒计时。「状态」显示真实运行或受阻原因。停电时目标回到原版行为，恢复供电后继续已设置的调谐。解除绑定或更换目标，需要重新供料和研究。

## 支持的目标

- 已分析的原版或自定义间歇泉、火山和气体喷口。
- 储油石及兼容资源储石。配套油井出液随倍率变化，继续使用原版供水、泄压和地面出口。
- 当前存档启用水生星球包时，可以调谐潮汐泉。吐水和补水能力随倍率调整，实际吐水受可用液体限制。

新绑定从 1 倍原喷发流量和 1.2 千瓦开始。既有激活沿用已保存的产量设置和功耗，继续在滑条里调整即可。

## 安装和构建

[复制安装说明](docs/install.txt) · [工坊上传说明](docs/workshop.md)

构建要求 Windows、PowerShell、Python 3、Roslyn C# 编译器和已安装《缺氧》的 Managed 目录。当前以游戏构建 766087 为目标。

在仓库根目录执行以下命令，把 Managed 目录改成游戏的实际路径。

```powershell
pwsh ./build.ps1 -GameManaged 'D:\Games\OxygenNotIncluded\OxygenNotIncluded_Data\Managed' -OutputDirectory ./dist/local
```

构建会验证原有 KAnim 图标和动画、执行产量与阶段测试，并核对安装 ZIP。安装包包含模组 DLL、Klei 元数据、原创机身动画与安装说明。机身上的缩影在游戏中读取当前目标的外观。

## 代码许可证 / Source code license

原创模组代码使用 **MPL-2.0**，包括已发布的 v0.2.2。机身美术、编译后的动画资源和工坊封面按各自适用的权利处理。

The original mod code is licensed under **MPL-2.0**, including the code in the published v0.2.2. The station artwork, compiled animation assets and Workshop cover have separate applicable rights.

[许可证 / License](LICENSE) · [授权范围与对应源码 / License scope and corresponding source](SOURCE-LICENSE.txt)
