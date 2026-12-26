import type { SelectOptionGroup } from '../EraSelect.vue'

export const categoryGroupsByChannel: Record<string, SelectOptionGroup[]> = {
  mod: [
    { options: [{ value: 'all', label: '全部类型' }] },
    { group: '世界元素', options: [{ value: 'worldgen', label: '世界生成 / 群系 / 维度 / 结构' }] },
    { group: '科技与农业', options: [{ value: 'technology', label: '科技 / 管道 / 自动化 / 能源' }, { value: 'food', label: '食物与烹饪 / 农业' }] },
    {
      group: '玩法与机制',
      options: [
        { value: 'game-mechanics', label: '游戏机制' }, { value: 'transportation', label: '运输' },
        { value: 'storage', label: '仓储' }, { value: 'magic', label: '魔法' },
        { value: 'adventure', label: '冒险' }, { value: 'decoration', label: '装饰' },
        { value: 'mobs', label: '生物' }, { value: 'utility', label: '实用' },
        { value: 'equipment', label: '装备与工具' }, { value: 'optimization', label: '性能优化' },
        { value: 'social', label: '信息与社交' }, { value: 'management', label: '服务器管理' },
        { value: 'library', label: '支持库' }
      ]
    }
  ],
  modpack: [
    {
      options: [
        { value: 'all', label: '全部类型' },
        { value: 'multiplayer', label: '多人' }, { value: 'optimization', label: '性能优化' },
        { value: 'challenging', label: '硬核' }, { value: 'combat', label: '战斗' },
        { value: 'quests', label: '任务' }, { value: 'technology', label: '科技' },
        { value: 'magic', label: '魔法' }, { value: 'adventure', label: '冒险' },
        { value: 'kitchen-sink', label: '水槽包' }, { value: 'lightweight', label: '轻量整合' },
        { value: 'vanilla-like', label: '原版改良' }
      ]
    }
  ],
  datapack: [
    {
      options: [
        { value: 'all', label: '全部类型' },
        { value: 'game-mechanics', label: '游戏机制' }, { value: 'worldgen', label: '世界生成' },
        { value: 'magic', label: '魔法' }, { value: 'adventure', label: '冒险' },
        { value: 'decoration', label: '装饰' }, { value: 'mobs', label: '生物' },
        { value: 'utility', label: '实用' }, { value: 'equipment', label: '装备与工具' },
        { value: 'optimization', label: '性能优化' }, { value: 'library', label: '支持库' }
      ]
    }
  ],
  resourcepack: [
    { options: [{ value: 'all', label: '全部类型' }] },
    {
      group: '风格',
      options: [
        { value: 'vanilla-like', label: '原版风' }, { value: 'realistic', label: '写实风' },
        { value: 'simplistic', label: '简洁' }, { value: 'themed', label: '主题化 / 中世纪' },
        { value: 'decoration', label: '装饰' }, { value: 'combat', label: '战斗' },
        { value: 'utility', label: '实用' }, { value: 'tweaks', label: '改良' },
        { value: 'cursed', label: '趣味' }
      ]
    },
    {
      group: '特性',
      options: [
        { value: 'entities', label: '含实体' }, { value: 'audio', label: '含声音' },
        { value: 'fonts', label: '含字体' }, { value: 'models', label: '含模型' },
        { value: 'locale', label: '含语言' }, { value: 'gui', label: '含 UI' },
        { value: 'core-shaders', label: '核心着色器' }, { value: 'modded', label: '兼容 Mod' }
      ]
    },
    {
      group: '分辨率',
      options: [
        { value: '8x-', label: '8x 或更低' }, { value: '16x', label: '16x' },
        { value: '32x', label: '32x' }, { value: '48x', label: '48x' },
        { value: '64x', label: '64x' }, { value: '128x', label: '128x' },
        { value: '256x', label: '256x' }, { value: '512x+', label: '512x 或更高' }
      ]
    }
  ],
  shader: [
    { options: [{ value: 'all', label: '全部类型' }] },
    {
      group: '风格',
      options: [
        { value: 'vanilla-like', label: '原版风' }, { value: 'fantasy', label: '幻想风' },
        { value: 'realistic', label: '写实风' }, { value: 'semi-realistic', label: '半写实风' },
        { value: 'cartoon', label: '卡通风' }
      ]
    },
    {
      group: '特性',
      options: [
        { value: 'colored-lighting', label: '彩色光照' }, { value: 'path-tracing', label: '路径追踪' },
        { value: 'pbr', label: 'PBR' }, { value: 'reflections', label: '反射' }
      ]
    },
    {
      group: '性能负荷',
      options: [
        { value: 'potato', label: '极低' }, { value: 'low', label: '低' },
        { value: 'medium', label: '中' }, { value: 'high', label: '高' }
      ]
    }
  ]
}

export const sortGroups: SelectOptionGroup[] = [
  {
    options: [
      { value: 'downloads', label: '下载量最多' },
      { value: 'relevance', label: '综合最热' },
      { value: 'updated', label: '最近更新' },
      { value: 'newest', label: '最新发布' }
    ]
  }
]
