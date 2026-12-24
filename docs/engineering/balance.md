# Balance notes

What three simulated weeks look like, what was changed because of it, and what was left alone. The numbers come from `LongRunTests`: six seats, 21 world days, seeds 1, 77
and 4242 with five rivals and nobody else, and seed 9 with a scripted person who looks in every two hours of a sixteen-hour day and four rivals. The person decides only from
`ViewFor` and orders only through `Execute`. Run it with `./heavy.sh ./test.sh sim "FullyQualifiedName~LongRun"`; each run also writes its table to
`tests/Farwake.Sim.Tests/bin/Debug/net10.0/long-run-<seed>.txt`.

**How often the rules are checked.** The invariants of CONTRACTS.md section 17 are checked after every event on days 1, 2 and 21, and after every twelfth event between. A check
costs more than most events. `FARWAKE_CHECK_ALL=1` checks after every one.

## What the runs say

* Nobody runs away with a world in the first week: the largest holding on day 7 was 23 to 28% of the 60 sites.
* Colonies do change hands: 109 to 141 captures a run, 55 to 87 of them from one captain to another.
* No deadlock. Every captain was still giving orders in the last three days, including those beaten down to three colonies.
* No colony with something left to order sat full and idle for longer than 9 hours. That was in the run with the scripted person; for rivals it was 2 hours.
* The state stays under 100 KB and fewer than 100 events are ever scheduled.
* Fuel bites. By day 7 a realm of 12 pays 172% for every launch.
* **The late game saturates.** Structures stop at level 10 and moorings are finite, so 13 to 23% of looks at a colony over three weeks found one with nothing left to order.
  From about the third week growth comes only from taking colonies. That is where the relay victory is meant to end things.
* **Command capacity limits captains in the middle game, not the late one.** Rivals were held back on 3 to 4% of thinks. Once every spire is finished there is far more room than anyone uses.

## Changes

### Moorings and dearer command

The first runs showed two faults that no price could mend. Ships had no limit, so leaders reached 10,000 to 25,000 of them by day 21 and one more raider meant nothing. And every captured colony
brought its own spire, so conquest paid for its own command: rivals were held back on 1% of thinks or fewer.

| | Before | After |
|---|---|---|
| Ships a leader has on day 21 | 10,000 to 25,000 | 1,700 to 2,500 |
| Rivals held back by command | 0 to 1% of thinks | 3 to 4% |
| Largest holding on day 7 | 23 to 28% | 23 to 30% |

* Each ship needs a mooring (an anchor five). A colony has 10, and 10 more per shipyard level.
* A spire gives one command per three levels, instead of one per level after the first.
* **The first ship of each kind always finds a mooring.** In the first run with moorings a captain beaten down to one colony kept 1,346 ships, was far over the limit, and so could never build the anchor
  needed to take anything back. `Moorings_limit_the_fleet_but_never_the_first_anchor` guards this.
* The idle check used to count every full colony. It now counts those with something left to order, and the table reports finished colonies separately.

### Dearer spires, tried and removed

Dearer spires (260/160 to 520/320) and steeper growth (`costGrowthPermille` 1550 to 1700) were tried, to make command capacity matter. Rivals' capacity on day 7 fell from 39-126 to 23-66,
but it still held captains back on 0 to 1% of thinks, so the change missed its purpose and was taken out. That trial also included changes to the rivals, so its other
figures do not show what the prices alone did.

What did help was how the rivals play:

| Observation in earlier runs | Change to the rivals | After |
|---|---|---|
| A victory on day 6 (seed 1) and day 9 (seed 77) | They leave a third relay alone for 14 days | No victory in 21 days |
| 37% of the map to one captain by day 7 (seed 1) | One spire at a time, only when room runs short, together with the rest of this table | 28% at most |
| A beaten captain stuck at one colony for two weeks | A captain's last colony is not raided, and size alone never puts a realm out of reach | At least 3 colonies on day 21 |
| Colonies full and idle for up to 26 h | Refineries first when fuel is short, a smaller fuel reserve | 1 h at most for rivals |
| Refused launches, each a slow exception, suspected of costing the most time | Fuel is worked out before the order is given | See Time below |

These were made over several runs, not one at a time, so the last column belongs to all of them together.

## Time

The aim was about 2 ms for a think. Measured in processor time while other work was running on the machine, seeds averaged 2.6 to 2.9 ms in the ordinary (Debug) build and 2.0 to
3.7 ms in Release, so **the aim is not reliably met**. Before launches were checked for fuel first, the Debug figure was 3.4 to 5.3 ms. The test only fails above 12 ms. The
four runs go side by side and took 74 s of clock on that busy machine.

Debug and Release runs of the same code gave identical tables, step for step.

## Tables

`cmd` is command used and available, `stock%` the average alloy store, `taken` captures of any site, `moves` reinforcements. These are from the rules as they stand now.

```
seed 1, five rivals
 day captain            col     cmd fuel%  ships  strike alloy/h stock%
   2 Magistrate Orlo      3     3/5   100     35     198     810      5
   2 The Quiet Fleet      4     5/6   108     31     208    1094      5
   2 Dame Ysolde Kerr     5     5/6   116     77     474    1374      5
   2 House Tamber         2     2/4   100     39     222     726      6
   2 Provost Ninefold     4     4/5   108     53     318    1036      8
   7 Magistrate Orlo      6     6/8   124    127     778    3960      3
   7 The Quiet Fleet     13   13/18   180    276    1716    9130      8
   7 Dame Ysolde Kerr    14   15/21   188    402    2564    9930      9
   7 House Tamber        13   13/15   180    591    3604    7972      7
   7 Provost Ninefold    11   11/16   164    515    3118    7730      6
  14 Magistrate Orlo     10   10/33   156   1087    7682    7070     35
  14 The Quiet Fleet      4    4/15   108    178    1516    3080     27
  14 Dame Ysolde Kerr     8    9/27   140    976   11626    5530     95
  14 House Tamber        19   19/58   228   1933   18350   13860     55
  14 Provost Ninefold    18   18/57   220   1852   12336   12810     54
  21 Magistrate Orlo     15   15/48   196   1638   17574   10500     61
  21 The Quiet Fleet      9   10/30   148    982    9242    6580     77
  21 Dame Ysolde Kerr    14   14/45   188   1634   15912   10080     44
  21 House Tamber        11   12/36   164   1208   11386    8260     87
  21 Provost Ninefold    10   10/33   156   1751   20896    6930     93
     captain            orders last3d taken battles raids scouts moves   fuel
     Magistrate Orlo      4178   1057    25     157    26   1259   551 301725
     The Quiet Fleet      4864    785    27     221    75   1303   605 308763
     Dame Ysolde Kerr     5992   1200    37     266   102   1313  1031 870668
     House Tamber         4860    489    28     146    28   1252   958 707883
     Provost Ninefold     4461    278    24     140    46   1115   835 725761
     141 sites changed hands, 87 between captains; largest holding on day 7 23 %; command full at 4% of thinks
     longest any colony sat full and idle with something left to order 2 h; 13% of looks found one with nothing left to order; state 72 KB; at most 91 scheduled events; victory: none 
     42947 steps, 7560 thinks averaging 1.81 ms of processor time; whole run 19.4 s of processor, 24.7 s of clock
seed 4242, five rivals
 day captain            col     cmd fuel%  ships  strike alloy/h stock%
   2 Magistrate Orlo      4     4/5   108     46     270    1236      4
   2 The Quiet Fleet      4     5/6   108     62     376    1196      7
   2 Dame Ysolde Kerr     5     5/6   116     64     408    1214      3
   2 House Tamber         3     3/4   100     66     384     772      9
   2 Provost Ninefold     2     2/4   100     43     246     570      2
   7 Magistrate Orlo      8    8/13   140    181    1090    5360      9
   7 The Quiet Fleet     16   16/20   204    370    2252   11140      9
   7 Dame Ysolde Kerr    10   10/14   156    331    1990    7160     11
   7 House Tamber        11   11/15   164    561    3370    7392      8
   7 Provost Ninefold    11   11/14   164    574    3568    7470      6
  14 Magistrate Orlo      3    3/12   100     73     550    2380     38
  14 The Quiet Fleet      3    4/12   100     46     256    2030     53
  14 Dame Ysolde Kerr    16   16/49   204   1742   15656   11360     63
  14 House Tamber        18   19/57   220   1976   18796   13160     59
  14 Provost Ninefold    19   19/60   228   2086   19222   13580     71
  21 Magistrate Orlo      4    4/15   108     59     366    2800     16
  21 The Quiet Fleet      8    9/27   140    410    3298    5880     32
  21 Dame Ysolde Kerr    10   13/33   156   1071   10788    6580     57
  21 House Tamber        20   20/63   236   2178   24080   13230     79
  21 Provost Ninefold    17   17/54   212   1858   15006   12740     84
     captain            orders last3d taken battles raids scouts moves   fuel
     Magistrate Orlo      3656    692    14     163    23   1287   384 104162
     The Quiet Fleet      4891    816    31     219    52   1293   568 181776
     Dame Ysolde Kerr     5258    663    26     283   113   1327   939 1406037
     House Tamber         4941   1002    28     141    19   1351  1027 778493
     Provost Ninefold     4535    730    25     109    27   1106   961 574252
     124 sites changed hands, 70 between captains; largest holding on day 7 27 %; command full at 3% of thinks
     longest any colony sat full and idle with something left to order 1 h; 15% of looks found one with nothing left to order; state 83 KB; at most 96 scheduled events; victory: none 
     38687 steps, 7560 thinks averaging 1.87 ms of processor time; whole run 19.6 s of processor, 24.6 s of clock
seed 77, five rivals
 day captain            col     cmd fuel%  ships  strike alloy/h stock%
   2 Magistrate Orlo      4     4/6   108     55     354    1002      3
   2 The Quiet Fleet      6     7/7   124     59     418    1652      5
   2 Dame Ysolde Kerr     4     4/6   108     52     360    1210      2
   2 House Tamber         4     4/6   108     52     306     906      5
   2 Provost Ninefold     4     5/6   108     79     460    1126      6
   7 Magistrate Orlo      6     6/9   124    139     890    4050      8
   7 The Quiet Fleet     12   13/21   172    320    2144    8320     12
   7 Dame Ysolde Kerr     7    7/11   132    212    1322    4940     10
   7 House Tamber        16   16/22   204    656    4018   10960      8
   7 Provost Ninefold    16   16/20   204    823    5176   11400      7
  14 Magistrate Orlo      3    3/12   100    326    2056    2380     49
  14 The Quiet Fleet     13   14/42   180   1406   14830    9520     84
  14 Dame Ysolde Kerr     1     2/6   100     43     370     700      0
  14 House Tamber        20   20/63   236   2192   20264   14840     76
  14 Provost Ninefold    22   23/69   252   2511   20398   16730     86
  21 Magistrate Orlo      5    5/18   116    429    2782    3500     24
  21 The Quiet Fleet      5    6/18   116    314    2192    4340     49
  21 Dame Ysolde Kerr     3    4/12   100     65     460    2100     13
  21 House Tamber        23   23/72   260   2518   26264   17150     94
  21 Provost Ninefold    23   23/72   260   2531   19780   17780     96
     captain            orders last3d taken battles raids scouts moves   fuel
     Magistrate Orlo      3690    763    13     134    12   1188   377 140543
     The Quiet Fleet      5145    983    25     258    73   1379   775 747699
     Dame Ysolde Kerr     3620    569    15     173    37   1189   312  97057
     House Tamber         5134    840    27     119    16   1217  1020 830466
     Provost Ninefold     5326    516    29     149    60   1271   896 811573
     109 sites changed hands, 55 between captains; largest holding on day 7 27 %; command full at 4% of thinks
     longest any colony sat full and idle with something left to order 2 h; 23% of looks found one with nothing left to order; state 82 KB; at most 89 scheduled events; victory: none 
     35565 steps, 7560 thinks averaging 1.79 ms of processor time; whole run 18.8 s of processor, 24.3 s of clock
seed 9, one scripted person and four rivals
 day captain            col     cmd fuel%  ships  strike alloy/h stock%
   2 Ines                 2     2/4   100     41     310     520     10
   2 Magistrate Orlo      5     6/6   116     83     538    1188      4
   2 The Quiet Fleet      6     6/7   124     81     570    1060     17
   2 Dame Ysolde Kerr     5     5/5   116    100     750    1296      4
   2 House Tamber         3     3/4   100     55     330     654      3
   7 Ines                 8    9/17   140    462    3994    4024     10
   7 Magistrate Orlo     14   14/19   188    308    1912   10042      8
   7 The Quiet Fleet      8    8/11   140    113     664    4990      3
   7 Dame Ysolde Kerr    17   18/20   212    599    3854   10755     12
   7 House Tamber         9    9/13   148    463    2800    6236      4
  14 Ines                13   13/42   180   1421   14356    9030     75
  14 Magistrate Orlo     13   14/42   180   1501   16730    9660     92
  14 The Quiet Fleet      7    9/21   132    450    3410    4680     19
  14 Dame Ysolde Kerr    18   18/57   220   1972   21062   12810     83
  14 House Tamber         8    9/27   140    872    7208    6090     69
  21 Ines                15   15/48   196   1638   16192    9940     99
  21 Magistrate Orlo      4    5/15   108    338    3190    3360     55
  21 The Quiet Fleet     15   16/48   196   1642   16610   10150     81
  21 Dame Ysolde Kerr    13   14/42   180   1487   15514    9310     83
  21 House Tamber        12   12/39   172   1312    9692   10080     87
     captain            orders last3d taken battles raids scouts moves   fuel
     Ines                 1568     90    20      43     0    263   234 407036
     Magistrate Orlo      4551    306    30     150    25   1287   644 763274
     The Quiet Fleet      4759    743    30     221    79   1358   625 648706
     Dame Ysolde Kerr     5453    726    32     219    67   1289   904 852613
     House Tamber         4438    640    26     130    31   1257   747 277255
     138 sites changed hands, 84 between captains; largest holding on day 7 28 %; command full at 4% of thinks
     longest any colony sat full and idle with something left to order 9 h; 17% of looks found one with nothing left to order; state 80 KB; at most 91 scheduled events; victory: none 
     38289 steps, 6048 thinks averaging 1.87 ms of processor time; whole run 18.4 s of processor, 23.4 s of clock
```
