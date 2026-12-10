import { StyleSheet, Text, View } from 'react-native';
import { Ionicons } from '@expo/vector-icons';
import type { FoundingMembershipOffer } from '../api/offers';
import { useI18n } from '../i18n';
import { colors, radii, spacing } from '../theme';
import { formatMoney } from '../utils/format';
import { AppImage } from './AppImage';

/** The free kit shown like any other item: photo, name, shop price crossed out and a FREE tag. */
export function FreeKitLine({ name, offer }: { name: string; offer: FoundingMembershipOffer | null }) {
  const { t } = useI18n();
  return (
    <View style={styles.row}>
      <View style={styles.photo}>
        {offer?.freeKitImageUrl ? (
          <AppImage uri={offer.freeKitImageUrl} style={styles.image} contentFit="contain" />
        ) : (
          <Ionicons name="gift" size={24} color={colors.pink} />
        )}
      </View>
      <View style={styles.body}>
        <Text style={styles.name} numberOfLines={2}>{name}</Text>
        <Text style={styles.meta}>{t('checkout.qtyShort', { count: 1 })}</Text>
      </View>
      <View style={styles.right}>
        {offer?.freeKitPrice ? (
          <Text style={styles.price}>{formatMoney(offer.freeKitPrice, 'INR')}</Text>
        ) : null}
        <View style={styles.tag}>
          <Text style={styles.tagText}>{t('checkout.free')}</Text>
        </View>
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  row: {
    flexDirection: 'row',
    alignItems: 'center',
    gap: 12,
    marginVertical: spacing.sm,
    padding: 10,
    borderRadius: radii.md,
    borderWidth: 1.5,
    borderColor: colors.yellow,
    backgroundColor: colors.white,
  },
  photo: {
    width: 56,
    height: 56,
    borderRadius: radii.sm,
    backgroundColor: colors.pinkSoft,
    alignItems: 'center',
    justifyContent: 'center',
    overflow: 'hidden',
  },
  image: { width: '100%', height: '100%' },
  body: { flex: 1, gap: 2 },
  name: { fontSize: 14, fontWeight: '700', color: colors.ink },
  meta: { fontSize: 12, color: colors.muted },
  right: { alignItems: 'flex-end', gap: 4 },
  price: { fontSize: 13, color: colors.muted, textDecorationLine: 'line-through' },
  tag: {
    paddingHorizontal: 10,
    paddingVertical: 3,
    borderRadius: radii.pill,
    backgroundColor: colors.success,
  },
  tagText: { fontSize: 12, fontWeight: '800', color: colors.white },
});
