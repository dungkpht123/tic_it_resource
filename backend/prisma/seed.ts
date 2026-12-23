import { PrismaClient, UserRole } from '@prisma/client';
import * as bcrypt from 'bcryptjs';
const prisma = new PrismaClient();
async function main() {
  const username = process.env.ADMIN_USERNAME || 'admin';
  const password = process.env.ADMIN_PASSWORD || 'CHANGE_ME';
  if (password === 'CHANGE_ME' || password.startsWith('CHANGE_ME')) throw new Error('Set a strong ADMIN_PASSWORD in .env before seeding');
  const passwordHash = await bcrypt.hash(password, 12);
  await prisma.user.upsert({ where: { username }, update: {}, create: { username, passwordHash, role: UserRole.ADMIN, fullName: 'IT Administrator' } });
  for (const app of ['Telegram','AnyDesk','TeamViewer','Zalo','UltraViewer','Other Applications']) {
    await prisma.applicationCatalog.upsert({ where: { appName: app }, update: {}, create: { appName: app, category: app === 'Telegram' || app === 'Zalo' ? 'Messaging' : 'Remote Access', defaultAction: 'DENY' } });
  }
}
main().finally(() => prisma.$disconnect());
