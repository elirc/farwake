# Balance notes

What three simulated weeks look like, what was changed because of it, and what was left alone. The numbers come from `LongRunTests`: six seats, 21 world days, seeds 1, 77
and 4242 with five rivals and nobody else, and seed 9 with a scripted person who looks in every two hours of a sixteen-hour day and four rivals. The person decides only from
`ViewFor` and orders only through `Execute`. Run it with `./heavy.sh ./test.sh sim "FullyQualifiedName~LongRun"`; each run also writes its table to
`tests/Farwake.Sim.Tests/bin/Debug/net10.0/long-run-<seed>.txt`.

**How often the rules are checked.** The invariants of CONTRACTS.md section 17 are checked after every event on days 1, 2 and 21, and after every twelfth event between. A check
costs more than most events. `FARWAKE_CHECK_ALL=1` checks after every one.

## What the runs say

* Nobody runs away with a world in the first week: the largest holding on day 7 was 23 to 28% of the 60 sites.
* Colonies do change hands: 73 to 101 captures a run, 19 to 47 of them from one captain to another.
* No deadlock. Every captain was still giving hundreds of orders in the last three days, including those beaten down to three colonies.
* No colony sat full with empty queues for longer than 8 hours, and that was in the run with the scripted person.
* The state stays under 100 KB and fewer than 100 events are ever scheduled.
* Fuel bites. By day 7 a realm of 12 pays 172% for every launch.
* **Command capacity hardly bites.** Rivals were held back by it on 1% of thinks or fewer. Each captured colony brings its own spire, so
  capacity grows with conquest. A bound that matters later would need a rule change, not a number.
* **Fleets grow without limit.** Ships have no upkeep, and structures stop at level 10, so sooner or later all output becomes ships: 10,000 to 24,000 of them by day 21
  for the leaders. Battles stay correct at that size, but one more raider means nothing. A world meant to last longer than about two weeks wants upkeep, a cap per colony or an end.

## Changes

`balance.v1.json` is unchanged.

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

`cmd` is command used and available, `stock%` the average alloy store, `taken` captures of any site, `moves` reinforcements.

```
seed 1, five rivals
 day captain            col     cmd fuel%  ships  strike alloy/h stock%
   2 Magistrate Orlo      6     6/9   124     55     354    1568      8
   2 The Quiet Fleet      5     5/7   116     37     222    1304      5
   2 Dame Ysolde Kerr     5     5/7   116     56     336    1336      5
   2 House Tamber         2     2/4   100     46     264     520      1
   2 Provost Ninefold     3     3/5   100     56     342    1004      4
   7 Magistrate Orlo     12   12/16   172    339    2296    7650     11
   7 The Quiet Fleet     11   12/19   164    275    2050    8062     12
   7 Dame Ysolde Kerr    17   18/28   212    601    3794   11840      8
   7 House Tamber         5     5/8   116    286    1772    3500      2
   7 Provost Ninefold    12   13/15   172    641    4106    8090     11
  14 Magistrate Orlo      8    8/14   140   3274   29870    5810     29
  14 The Quiet Fleet      4     4/8   108    660    4264    3360     40
  14 Dame Ysolde Kerr    21   21/34   244   7849   83574   14980     34
  14 House Tamber         8   10/13   140   1147    8766    5600     29
  14 Provost Ninefold    18   18/23   220  10711   99636   13440     33
  21 Magistrate Orlo      9    9/15   148   7933   77566    6860     36
  21 The Quiet Fleet      5     5/8   116   1933   19598    4060     30
  21 Dame Ysolde Kerr    19   19/33   228  17650  193044   13580     31
  21 House Tamber         9    9/15   148   1506   14204    6300     25
  21 Provost Ninefold    17   17/21   212  21225  204794   12740     37
     captain            orders last3d taken battles raids scouts moves   fuel
     Magistrate Orlo      6413   1237    19     139    20   1273   875 371626
     The Quiet Fleet      5363    684    18     161    16   1350   597 172242
     Dame Ysolde Kerr    10357   1826    23     242   113   1394  1528 1271572
     House Tamber         5071    904    10      79     8   1320   738 246130
     Provost Ninefold     9536   1929    18      96    38   1370  1277 826869
     88 sites changed hands, 34 between captains; largest holding on day 7 28 %; command full at 0% of thinks
     longest any colony sat full with empty queues 1 h; state 88 KB; at most 82 scheduled events; victory: none 
     62253 steps, 7560 thinks averaging 2.90 ms of processor time; whole run 31.8 s of processor, 73.9 s of clock
seed 4242, five rivals
 day captain            col     cmd fuel%  ships  strike alloy/h stock%
   2 Magistrate Orlo      4     4/6   108     60     354    1266      6
   2 The Quiet Fleet      7     8/8   132     49     286    1842      5
   2 Dame Ysolde Kerr     5     5/7   116     50     292    1230      3
   2 House Tamber         4     4/7   108     77     444     906      3
   2 Provost Ninefold     2     2/4   100     39     222     520      0
   7 Magistrate Orlo     10   11/17   156    329    2282    7340     11
   7 The Quiet Fleet     14   15/21   188    334    2572    9160      8
   7 Dame Ysolde Kerr    11   11/15   164    310    1848    7980      4
   7 House Tamber        12   12/17   172    656    3944    8460      6
   7 Provost Ninefold    11   11/20   164    582    3678    7240      6
  14 Magistrate Orlo     12   12/20   172   5762   52400    8960     30
  14 The Quiet Fleet      7    8/13   132    398    2938    5180     26
  14 Dame Ysolde Kerr    13   13/20   180   3129   33050    9310     34
  14 House Tamber        14   14/21   188   6755   64340   10080     30
  14 Provost Ninefold    13   13/21   180   5473   54500    9100     28
  21 Magistrate Orlo     14   14/25   188   9467   86096   10360     29
  21 The Quiet Fleet      8    8/13   140   4488   47070    5880     29
  21 Dame Ysolde Kerr    11   11/17   164   5379   59132    8260     29
  21 House Tamber        11   11/18   164  13181  124406    7980     27
  21 Provost Ninefold    15   15/22   196  11871  104092   10500     37
     captain            orders last3d taken battles raids scouts moves   fuel
     Magistrate Orlo      6763   1331    18      92    13   1304  1020 496447
     The Quiet Fleet      6662   1197    27     253    51   1358  1142 597101
     Dame Ysolde Kerr     7738   1327    19     160    29   1428  1374 591954
     House Tamber         7349   1201    17      85    16   1404  1104 598164
     Provost Ninefold     7513   1372    20     121    35   1378  1189 750732
     101 sites changed hands, 47 between captains; largest holding on day 7 23 %; command full at 0% of thinks
     longest any colony sat full with empty queues 0 h; state 88 KB; at most 83 scheduled events; victory: none 
     57777 steps, 7560 thinks averaging 2.83 ms of processor time; whole run 31.0 s of processor, 73.8 s of clock
seed 77, five rivals
 day captain            col     cmd fuel%  ships  strike alloy/h stock%
   2 Magistrate Orlo      5     5/7   116     74     480    1404      6
   2 The Quiet Fleet      6     7/9   124     56     328    1738      4
   2 Dame Ysolde Kerr     6    6/10   124     84     576    1324      7
   2 House Tamber         4     4/6   108     78     450    1036      5
   2 Provost Ninefold     4     4/6   108     94     564    1126      6
   7 Magistrate Orlo      9    9/14   148    295    1990    6160     15
   7 The Quiet Fleet     14   14/21   188    258    1688    9170     13
   7 Dame Ysolde Kerr    17   17/23   212    385    2420   12500      9
   7 House Tamber         9   11/13   148    596    3956    7110     13
   7 Provost Ninefold     8    9/12   140    504    3230    6160     10
  14 Magistrate Orlo      7    7/11   132   1553    9732    5460     38
  14 The Quiet Fleet      3     3/7   100    260    2758    2100     16
  14 Dame Ysolde Kerr    16   16/23   204  11507  119498   12600     40
  14 House Tamber        19   19/28   228  12835  116474   14700     30
  14 Provost Ninefold    14   14/22   188   8057   76316   10360     34
  21 Magistrate Orlo      7    7/11   132   2576   18440    5460     31
  21 The Quiet Fleet      3     4/7   100    161    1234    2100     21
  21 Dame Ysolde Kerr    16   16/23   204  23818  244040   12600     42
  21 House Tamber        18   18/27   220  22836  224024   13720     30
  21 Provost Ninefold    15   15/23   196  17006  165272   11340     34
     captain            orders last3d taken battles raids scouts moves   fuel
     Magistrate Orlo      5747   1086    12     150    14   1147   746 251733
     The Quiet Fleet      4748    540    20     168    20   1385   503 188491
     Dame Ysolde Kerr    10763   1970    20     142    48   1420  1331 761568
     House Tamber         9082   1664    20     114    29   1384  1375 838351
     Provost Ninefold     8389   1712    15     109    32   1375  1236 699169
     87 sites changed hands, 33 between captains; largest holding on day 7 28 %; command full at 1% of thinks
     longest any colony sat full with empty queues 1 h; state 91 KB; at most 87 scheduled events; victory: none 
     47865 steps, 7560 thinks averaging 2.81 ms of processor time; whole run 30.5 s of processor, 71.9 s of clock
seed 9, one scripted person and four rivals
 day captain            col     cmd fuel%  ships  strike alloy/h stock%
   2 Ines                 2     2/7   100     15      94     450     13
   2 Magistrate Orlo      5     5/7   116     73     444    1350      6
   2 The Quiet Fleet      9    9/11   148     92     540    1822      7
   2 Dame Ysolde Kerr     4     4/6   108     73     498    1226      2
   2 House Tamber         3     3/5   100     74     438     700      3
   7 Ines                 9    9/53   148    605    5482    5102      9
   7 Magistrate Orlo     14   14/21   188    451    2970    9990     13
   7 The Quiet Fleet     10   10/13   156    272    1784    7440     10
   7 Dame Ysolde Kerr    15   15/20   196    459    2884   10780     11
   7 House Tamber         9    9/13   148    447    2746    6220      5
  14 Ines                11   11/93   164   7918   84442    8260     16
  14 Magistrate Orlo     14   14/21   188   6324   68036   10640     20
  14 The Quiet Fleet      6    7/11   124    338    2396    4200     15
  14 Dame Ysolde Kerr    17   17/22   212  11667  119686   13020     41
  14 House Tamber        11   11/17   164   4549   42194    8260     20
  21 Ines                11   11/94   164  18469  205978    8260     19
  21 Magistrate Orlo     13   13/20   180  12282  126998    9940     31
  21 The Quiet Fleet      6    7/11   124    845    5780    4200     26
  21 Dame Ysolde Kerr    16   16/21   204  21327  229912   12320     38
  21 House Tamber        13   13/19   180  12059  101996    9660     29
     captain            orders last3d taken battles raids scouts moves   fuel
     Ines                 3132    514    11      22     0    314   960 287692
     Magistrate Orlo      8048   1694    16     123    32   1347  1121 611614
     The Quiet Fleet      5398    784    15     181     9   1365   724 300498
     Dame Ysolde Kerr    10267   1878    18     192   103   1402  1393 985594
     House Tamber         7429   1450    13      73    25   1317  1130 539567
     73 sites changed hands, 19 between captains; largest holding on day 7 25 %; command full at 0% of thinks
     longest any colony sat full with empty queues 8 h; state 85 KB; at most 95 scheduled events; victory: none 
     64321 steps, 6048 thinks averaging 2.61 ms of processor time; whole run 25.8 s of processor, 69.2 s of clock
```
